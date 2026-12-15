namespace Graph.Domain;

// Step identifiers are local to one method in one snapshot.
public record FlowBranch(string Label, int To);
public record FlowCall(string Target, string Kind, int Line, bool Primary = false,
    string? Registration = null, int? RegistrationLine = null, bool ValidationCandidate = false);
// A source-derived description for display. It does not establish an effect.
public record FlowHint(string Role, string Subject, string Title);
public record FlowStep(int Id, string Kind, string Label, int Line, int End, string Source,
    List<FlowBranch> Branches, List<FlowCall> Calls, FlowHint? Hint = null, int? StartOffset = null, int? EndOffset = null,
    ControlFlow? Callback = null, ScenarioRule? Rule = null, string? CreatedMember = null,
    string?[]? Forwarded = null);
public record ControlFlow(string Owner, int? First, List<FlowStep> Steps, List<string> Warnings, string[]? Parameters = null);
