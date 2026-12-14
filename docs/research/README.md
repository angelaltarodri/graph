# Research and ideas

The linked work items carry the priority and acceptance decisions. Preserve competing explanations here until evidence supports a choice.

## Can we find implementations of the same rule?

[Rule discovery](../work/GRAPH-009.md) starts with two different questions. A normalized syntax tree can find copied expressions with different variable names. Similarity search can connect different implementations with similar intent. Neither establishes equivalence in the presence of currency precision, rounding, date conventions or different units. Revisit after assembling a reviewed set of equivalent and deliberately different examples. Keep constants, types and rounding operations visible.

## Where would AI help?

[Semantic descriptions](../work/GRAPH-015.md) could group related evidence and explain poorly named methods. Compare them to the existing display-name and assertion summaries. Score label accuracy separately from reference accuracy. Reject a generated guarantee of idempotency based only on a preliminary existence check. Preserve human corrections.

## Which performance improvement matters?

Cold scans, reopening a snapshot, live changes, and browser navigation have different costs. A stored snapshot helps repeated inputs. An edit still requires rebinding affected symbols. Compare project dependency invalidation with compiler tree reuse on an isolated source fixture. Require equivalent node and edge sets before adopting the faster approach.

## How should collaboration work?

[Advanced annotations](../work/GRAPH-017.md) could add personal, shared and generated layers. Keep private user notes local by default. A shared layer needs explicit publishing, authorship, a review history and conflict resolution. Revisit when there is a concrete team workflow.
