namespace Graph.Domain;

// Inert expression data for a single decision. Unknown leaves are intentional.
public record ScenarioTerm(string Op, string? Value = null, string? Type = null, params ScenarioTerm[] Args);
public record ScenarioOrigin(string Owner, int Line);
public record ScenarioRule(ScenarioTerm Test, List<ScenarioOrigin> Sources);
