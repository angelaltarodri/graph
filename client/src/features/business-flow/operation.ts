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

// One delegation layer. Separate local IDs from their display IDs, including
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
  const plans = new Map<number, Call>();
  const bodies = new Map<string, Flow>();
  if (!detailed)
    for (const s of root.steps) {
      const c = destination(s, entry);
      if (!c || c.target === root.owner || !nodes.has(c.target)) continue;
      if (plans.size >= 6) {
        warnings.push('Additional calls are available in step details.');
        break;
      }
      plans.set(s.id, c);
    }
  await Promise.all(
    [...new Set([...plans.values()].map((c) => c.target))].map(async (id) => {
      try {
        const child = await get(id);
        if (child.first != null && child.owner === id) bodies.set(id, child);
      } catch {
        warnings.push('A delegated method could not be opened.');
      }
    }),
  );
  function append(
    flow: Flow,
    context: string,
    continuation: Step['branches'] = [],
    outer = false,
    scope = 'root',
    bindings = new Map<string, string>(),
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
        branches: s.branches.map((b) => ({ ...b, to: ids.get(b.to)! })),
      };
      if (!outer && ['return', 'exit'].includes(s.kind) && continuation.length) {
        copy.branches = continuation.map((b) => ({ ...b, label: 'Resume' }));
        copy.kind = 'resume';
        copy.label = s.kind === 'exit' ? s.label : 'Return to caller';
      }
      steps.push(copy);
      const plan = outer ? plans.get(s.id) : undefined;
      const child = plan && bodies.get(plan.target);
      if (plan && child) {
        const dest = nodes.get(plan.target)!;
        const name = label(dest);
        const via =
          plan.kind === 'implementation'
            ? 'implementation'
            : plan.kind === 'dispatch'
              ? 'dispatch'
              : 'delegated';
        copy.kind = via;
        copy.label = name;
        copy.hint = { title: name, role: via, subject: name };
        const forwarded = new Map<string, string>();
        // Preserve direct positional inputs only, never guess mediator wrapper fields.
        if (plan.kind !== 'dispatch')
          child.parameters?.forEach((param, i) => {
            const path = s.forwarded?.[i];
            if (path) forwarded.set(param, path);
          });
        const to = append(
          child,
          callKinds[plan.kind] + ' · ' + dest.detail + '.' + dest.name,
          copy.branches,
          false,
          'call' + s.id,
          forwarded,
        );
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
