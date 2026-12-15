import type { Call, Flow, Step } from '../control-flow/flow-model';
import type { Vertex } from '../../model';

export const callKinds: Record<string, string> = {
  dispatch: 'Inferred handler',
  candidate: 'Possible handler',
  implementation: 'Registered implementation',
  possibleImplementation: 'Possible implementation',
  calls: 'Call',
  tests: 'Call',
};

function destination(step: Step, entry: boolean) {
  if (step.callback || !['action', 'return'].includes(step.kind)) return;
  const calls = step.calls.filter((c) => c.primary);
  if (calls.some((c) => ['candidate', 'possibleImplementation'].includes(c.kind))) return;
  const inferred = calls.filter((c) => ['dispatch', 'implementation'].includes(c.kind));
  if (inferred.length === 1) return inferred[0];
  if (entry && calls.length === 1 && calls[0].kind === 'calls') return calls[0];
  return;
}

// Require both a conditional exit and a normal continuation.
function validationBody(flow: Flow) {
  return (
    flow.steps.length <= 32 &&
    flow.steps.every((s) =>
      s.calls.every((c) => c.kind !== 'candidate' && c.kind !== 'possibleImplementation'),
    ) &&
    flow.steps.some((s) => s.kind === 'decision') &&
    flow.steps.some((s) => s.kind === 'throw' || s.kind === 'exceptionCall') &&
    flow.steps.some((s) => s.kind === 'exit' || s.kind === 'return') &&
    flow.steps.every(
      (s) =>
        !s.callback && ['decision', 'action', 'throw', 'exceptionCall', 'return', 'exit'].includes(s.kind),
    )
  );
}
function validationCall(s: Step) {
  const primary = s.calls.filter((c) => c.primary);
  if (
    s.kind === 'action' &&
    !s.callback &&
    s.branches.length === 1 &&
    primary.length === 1 &&
    primary[0].kind === 'calls' &&
    primary[0].validationCandidate
  )
    return primary[0];
  return;
}

// Separate local IDs from their display IDs, including
// repeated calls to one method. Never send a child line to the caller's file.
export async function operation(
  root: Flow,
  entry: boolean,
  get: (id: string) => Promise<Flow>,
  nodes: Map<string, Vertex>,
  label: (v: Vertex) => string,
  detailed = false,
): Promise<Flow> {
  let serial = 0;
  const steps: Step[] = [];
  const warnings = [...root.warnings];
  const plans = new Map<Step, Call>();
  const validations = new Map<Step, Call>();
  const bodies = new Map<string, Flow>();
  if (!detailed)
    for (const s of root.steps) {
      if (validationCall(s)) continue;
      const c = destination(s, entry);
      if (!c || c.target === root.owner || !nodes.has(c.target)) continue;
      if (plans.size >= 6) {
        warnings.push('Additional calls are available in step details.');
        break;
      }
      plans.set(s, c);
    }
  const read = async (calls: Map<Step, Call>) =>
    Promise.all(
      [...new Set([...calls.values()].map((c) => c.target))]
        .filter((id) => !bodies.has(id))
        .map(async (id) => {
          try {
            const child = await get(id);
            if (child.first != null && child.owner === id) bodies.set(id, child);
          } catch {
            warnings.push('A delegated method could not be opened.');
          }
        }),
    );
  await read(plans);
  if (!detailed) {
    // One validation layer, even when the root is a controller or inline route.
    // Preserve source order even when requests complete out of order.
    const candidates = new Set([
      root,
      ...[...plans.values()].map((c) => bodies.get(c.target)).filter((f): f is Flow => !!f),
    ]);
    for (const flow of candidates) {
      for (const s of flow.steps) {
        const c = validationCall(s);
        if (!c || c.target === flow.owner || c.target === root.owner || !nodes.has(c.target)) continue;
        if (validations.size >= 8) {
          warnings.push('More validation calls are available in step details.');
          break;
        }
        validations.set(s, c);
      }
    }
    await read(validations);
  }
  let checksLeft = 12;
  function append(
    flow: Flow,
    context: string,
    continuation: Step['branches'] = [],
    outer = false,
    scope = 'root',
    bindings = new Map<string, string>(),
    validator?: number,
  ) {
    const ids = new Map(flow.steps.map((s) => [s.id, outer ? s.id : --serial]));
    if (!outer) warnings.push(...flow.warnings.map((w) => context + ' · ' + w));
    for (const s of flow.steps) {
      const copy: Step = {
        ...s,
        id: ids.get(s.id)!,
        localId: s.id,
        owner: flow.owner,
        context,
        scope,
        bindings,
        validator,
        branches: s.branches.map((b) => ({ ...b, to: ids.get(b.to)! })),
      };
      if (!outer && ['return', 'exit'].includes(s.kind) && continuation.length) {
        copy.branches = continuation.map((b) => ({ ...b, label: 'Resume' }));
        copy.kind = 'resume';
        copy.label = s.kind === 'exit' ? s.label : 'Return to caller';
      }
      steps.push(copy);
      const check = validator == null ? validations.get(s) : undefined;
      const plan = check ?? (outer ? plans.get(s) : undefined);
      const child = plan && bodies.get(plan.target);
      if (check && (!child || !validationBody(child) || checksLeft <= 0)) {
        if (checksLeft <= 0) warnings.push('More validation calls are available in step details.');
        continue;
      }
      if (plan && child) {
        const dest = nodes.get(plan.target)!;
        const name = check ? s.hint?.title || label(dest) : label(dest);
        const via =
          plan.kind === 'implementation'
            ? 'implementation'
            : plan.kind === 'dispatch'
              ? 'dispatch'
              : 'delegated';
        copy.kind = check ? 'validation' : via;
        copy.label = name;
        copy.hint = { title: name, role: via, subject: name };
        const forwarded = new Map<string, string>();
        // Preserve direct positional inputs only, never guess mediator wrapper fields.
        if (plan.kind !== 'dispatch')
          child.parameters?.forEach((param, i) => {
            const path = s.forwarded?.[i];
            if (!path) return;
            if (outer) forwarded.set(param, path);
            else {
              const [prefix, ...suffix] = path.split('.');
              const parent = bindings.get(prefix);
              if (parent) forwarded.set(param, [parent, ...suffix].join('.'));
            }
          });
        const start = steps.length;
        if (check) checksLeft--;
        const to = append(
          child,
          callKinds[plan.kind] + ' · ' + dest.detail + '.' + dest.name,
          copy.branches,
          false,
          'call' + copy.id,
          forwarded,
          check ? copy.id : undefined,
        );
        if (check) {
          const inside = steps.slice(start);
          const failures = inside.filter((x) => x.kind === 'throw' || x.kind === 'exceptionCall');
          for (const failure of failures) {
            const causes = inside.filter((x) => x.branches.some((b) => b.to === failure.id));
            const condition = causes[0];
            if (causes.length !== 1 || condition.kind !== 'decision' || failure.hint) continue;
            const title =
              condition.hint?.role === 'guard'
                ? condition.hint.subject
                : condition.hint?.title?.replace(/\?$/, '');
            if (
              title &&
              !/^(Do |Does |Is |Are |Any )/.test(title) &&
              condition.branches.find((b) => b.to === failure.id)?.label === 'Yes'
            )
              failure.hint = {
                role: 'reject',
                subject: '',
                title: 'Reject · ' + title,
              };
          }
          copy.validation = {
            members: inside.map((x) => x.id),
            failures: failures.map((x) => x.id),
            decisions: inside.filter((x) => x.kind === 'decision').map((x) => x.id),
            next: copy.branches[0].to,
          };
        }
        copy.branches = [{ label: via === 'delegated' ? 'Call' : 'Inferred', to }];
      } else if (s.callback?.first != null) {
        const to = append(s.callback, 'Callback · ' + (s.hint?.title || s.label), [], false, scope, bindings);
        copy.kind = 'callback';
        // The callback is explorable independently. Its invocation, repetition
        // and completion cannot be inferred just from the argument syntax.
        copy.branches = [
          { label: 'If invoked', to },
          ...copy.branches.map((b) => ({ ...b, label: 'Caller path' })),
        ];
      }
    }
    return ids.get(flow.first!)!;
  }
  append(root, '', [], true);
  return { ...root, steps, warnings: [...new Set(warnings)] };
}
