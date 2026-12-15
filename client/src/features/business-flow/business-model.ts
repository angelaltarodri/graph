import type { Flow, Step } from '../control-flow/flow-model';
import type { Lineage, Access, Save } from '../../lineage-model';
import type { Edge, Vertex } from '../../model';

export type Effect = { step: number; kind: string; table?: string; line: number };
export type Block = { id: number; members: Step[]; failures: Step[]; effects: Effect[]; title: string };
export type Story = {
  flow: Flow;
  blocks: Map<number, Block>;
  // Maps original steps (including folded exits) to their visible card.
  visible: Map<number, number>;
};

export function relatedTests(owner: string, edges: Edge[], nodes: Map<string, Vertex>) {
  const ids = new Set(edges.filter((e) => e.kind === 'tests' && e.to === owner).map((e) => e.from));
  return [...ids].map((id) => nodes.get(id)).filter((v): v is Vertex => v?.kind === 'test');
}

// Older snapshots only carry a line. Refuse ambiguous matches on those versions.
function effectsByStep(flow: Flow, lineage?: Lineage) {
  const result = new Map<number, Effect[]>();
  if (!lineage) return result;
  const names = new Map(lineage.tables.map((t) => [t.id, t.name]));
  const owners = new Set(flow.steps.map((s) => s.owner ?? flow.owner));
  const sites: (Access | Save)[] = [...lineage.accesses, ...lineage.saves].filter((x) => owners.has(x.owner));
  for (const site of sites) {
    const matches = flow.steps.filter(
      (s) =>
        (s.owner ?? flow.owner) === site.owner &&
        s.kind !== 'callback' &&
        s.kind !== 'exit' &&
        s.kind !== 'unknown' &&
        (site.site != null
          ? s.startOffset != null &&
            s.endOffset != null &&
            s.startOffset <= site.site &&
            s.endOffset > site.site
          : s.line <= site.line && s.end >= site.line),
    );
    // Repeated invocations of one validator have separate display scopes.
    const occurrences = new Map<string, Step[]>();
    for (const match of matches) {
      const scope = match.scope ?? 'root';
      if (!occurrences.has(scope)) occurrences.set(scope, []);
      occurrences.get(scope)!.push(match);
    }
    for (const occurrence of occurrences.values()) {
      if (occurrence.length !== 1) continue;
      const id = occurrence[0].id;
      const effect: Effect =
        'kind' in site
          ? { step: id, kind: site.kind, table: names.get(site.table), line: site.line }
          : { step: id, kind: 'save', line: site.line };
      if (!result.has(id)) result.set(id, []);
      result.get(id)!.push(effect);
    }
  }
  return result;
}

const failed = (s: Step) =>
  s.kind === 'throw' ||
  s.kind === 'exceptionCall' ||
  (s.kind === 'return' && s.hint?.role === 'http' && /^Return HTTP [45]/.test(s.hint.title));
const dispatch = (s: Step) =>
  s.calls.some((c) => ['dispatch', 'candidate', 'implementation', 'possibleImplementation'].includes(c.kind));
const save = (sites: Effect[]) => sites.some((x) => x.kind === 'save');
const writes = (sites: Effect[]) => sites.some((x) => x.kind !== 'read');

function describe(step: Step, sites: Effect[]) {
  if (
    step.hint?.role === 'http' ||
    step.hint?.role === 'return' ||
    step.hint?.role === 'identity' ||
    step.hint?.role === 'assertion'
  )
    return step.hint.title;
  if (step.kind === 'resume') return step.label;
  if (step.kind === 'callback') return step.hint?.title || 'Pass callback';
  if (step.kind === 'action' && save(sites)) return 'Save changes';
  if (step.kind === 'return') return step.label === 'Return' ? 'Return' : 'Return result';
  if (step.kind === 'exceptionCall') return 'Exit through throwing helper';
  if (step.hint?.role === 'prepare' && sites.some((e) => e.kind === 'read'))
    return 'Read ' + step.hint.subject;
  return step.hint?.title || step.label;
}

function summarize(members: Step[], failures: Step[], effects: Effect[]) {
  const first = members[0];
  const last = members.at(-1)!;
  if (members.length === 1) return describe(first, effects);
  const subjects = [
    ...new Set(
      members
        .filter((s) => s.kind === 'action')
        .map((s) => s.hint?.subject)
        .filter(Boolean),
    ),
  ];
  if (failures.length) {
    if (failures.every((f) => f.hint?.role === 'http'))
      return 'Validate request · ' + failures.length + ' rejection' + (failures.length === 1 ? '' : 's');
    if (last.hint?.role === 'create') return 'Validate and ' + last.hint.title.toLowerCase();
    if (subjects.length)
      return (
        'Check ' +
        subjects
          .filter((x) => !x?.endsWith(' exists') || !subjects.includes(x.slice(0, -7)))
          .slice(0, 3)
          .join(' · ')
      );
    if (failures.length === 1) return 'Check condition · ' + (first.hint?.title || first.label);
    return 'Check ' + failures.length + ' conditions';
  }
  if (last.kind === 'decision') return describe(last, effects);
  if (last.hint?.role === 'initialize') return last.hint.title;
  if (last.hint?.role === 'extract') return describe(first, effects);
  if (subjects.length)
    return (
      'Prepare ' +
      subjects.slice(0, 3).join(' · ') +
      (subjects.length > 3 ? ' +' + (subjects.length - 3) : '')
    );
  return describe(first, effects);
}

// Fold single-entry sequences in successor order. A guard may absorb only a
// private terminal error. Every other alternative and join remains navigable.
export function businessFlow(
  source: Flow,
  lineage?: Lineage,
  expanded = new Set<number>(),
  detailed = false,
): Story {
  const effects = effectsByStep(source, lineage);
  const sites = (s: Step) => effects.get(s.id) ?? [];
  const byId = new Map(source.steps.map((s) => [s.id, s]));
  const summaries = new Map<number, Step>();
  // Scenarios and expanded checks follow the original decisions and joins.
  for (const s of source.steps) {
    const check = s.validation;
    if (
      !check ||
      detailed ||
      expanded.has(s.id) ||
      check.failures.length > 3 ||
      check.members.some((id) => writes(sites(byId.get(id)!)))
    )
      continue;
    const branches = [
      { label: 'Pass', to: check.next },
      ...check.failures.map((to, i) => ({
        label: check.failures.length === 1 ? 'Reject' : 'Reject ' + (i + 1),
        to,
      })),
    ];
    summaries.set(s.id, { ...s, branches });
  }
  const incoming = new Map<number, number>();
  for (const s of source.steps) for (const b of s.branches) incoming.set(b.to, (incoming.get(b.to) || 0) + 1);
  const privateStep = (s: Step) => s.id !== source.first && incoming.get(s.id) === 1;
  const guard = (s: Step) => {
    if (
      s.kind !== 'decision' ||
      s.validator != null ||
      s.hint?.role === 'choice' ||
      s.branches.length !== 2 ||
      writes(sites(s))
    )
      return;
    const errors = s.branches.map((e) => byId.get(e.to)!).filter(failed);
    if (errors.length === 1 && privateStep(errors[0]) && !writes(sites(errors[0]))) return errors[0];
    return;
  };
  const simple = (s: Step) =>
    s.kind === 'action' &&
    !dispatch(s) &&
    !writes(sites(s)) &&
    s.hint?.role === 'prepare' &&
    s.branches.length === 1;
  const blocks = new Map<number, Block>();
  const visible = new Map<number, number>();
  const cards: Step[] = [];
  const queue = source.first == null ? [] : [source.first];
  for (const id of queue) {
    if (visible.has(id)) continue;
    const members: Step[] = [],
      failures: Step[] = [];
    let current = summaries.get(id) ?? byId.get(id)!;
    if (summaries.has(id)) {
      for (const inner of current.validation!.members)
        if (!current.validation!.failures.includes(inner)) visible.set(inner, id);
    }
    let next = current.branches;
    while (true) {
      members.push(current);
      next = current.branches;
      if (current.validator != null) break;
      const failure = guard(current);
      if (failure) {
        failures.push(failure);
        members.push(failure);
        next = current.branches.filter((e) => e.to !== failure.id).map((e) => ({ ...e, label: 'Continue' }));
      }
      if (next.length !== 1) break;
      if (!failure && !simple(current)) {
        const extract = byId.get(next[0].to)!;
        if (
          current.hint?.role === 'invoke' &&
          current.hint.subject &&
          extract.hint?.role === 'extract' &&
          current.hint.subject === extract.hint.subject &&
          extract.owner === current.owner &&
          extract.scope === current.scope &&
          privateStep(extract) &&
          !sites(extract).length &&
          !sites(current).length &&
          !current.validation &&
          !extract.calls.length &&
          extract.branches.length === 1
        ) {
          members.push(extract);
          next = extract.branches;
        }
        break;
      }
      const dest = byId.get(next[0].to)!;
      if (
        dest.owner !== current.owner ||
        dest.scope !== current.scope ||
        dest.hint?.role === 'choice' ||
        dest.context !== current.context ||
        !privateStep(dest) ||
        (dispatch(dest) && !guard(dest)) ||
        members.length >= 14
      )
        break;
      const prepare = simple(dest) && (!failures.length || !!guard(byId.get(dest.branches[0].to)!));
      const assign = failure && dest.kind === 'action' && dest.hint?.role === 'create' && !save(sites(dest));
      const predicate =
        simple(current) &&
        dest.kind === 'decision' &&
        current.hint?.subject === dest.hint?.subject &&
        !failures.length &&
        !writes(sites(dest));
      const initialize =
        simple(current) && dest.hint?.role === 'initialize' && !failures.length && !sites(dest).length;
      if (!guard(dest) && !prepare && !assign && !predicate && !initialize) break;
      current = dest;
    }
    const observations = members.flatMap(sites);
    const title = summarize(members, failures, observations);
    const block = { id, members, failures, effects: observations, title };
    for (const s of members) {
      visible.set(s.id, detailed || expanded.has(id) ? s.id : id);
      blocks.set(s.id, block);
    }
    if (expanded.has(id) || detailed)
      cards.push(...members.map((m) => ({ ...m, label: describe(m, sites(m)) })));
    else {
      const kind = failures.length
        ? 'validation'
        : current.hint?.role === 'assertion'
          ? 'assertion'
          : current.kind === 'action' && save(observations)
            ? 'save'
            : current.kind !== 'action'
              ? current.kind
              : observations.length
                ? 'effect'
                : members.length > 1
                  ? 'group'
                  : current.kind;
      cards.push({
        ...members[0],
        kind,
        label: title,
        branches: next,
        end: Math.max(...members.map((s) => s.end)),
        calls: members.flatMap((s) => s.calls),
        source: members.map((s) => s.source).join(' '),
      });
    }
    queue.push(...next.map((b) => b.to));
  }
  return { flow: { ...source, steps: cards }, blocks, visible };
}
