namespace Graph.Domain;

// Step identifiers are local to one method in one snapshot.
public record FlowBranch(string Label, int To);
public record FlowCall(string Target, string Kind, int Line);
public record FlowStep(int Id, string Kind, string Label, int Line, int End, string Source,
    List<FlowBranch> Branches, List<FlowCall> Calls);
public record ControlFlow(string Owner, int? First, List<FlowStep> Steps, List<string> Warnings);
