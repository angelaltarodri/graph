namespace Graph.Domain;

// Keep facts independent of the resolved model. A mapping in another file can move
// without invalidating the query that references its entity.
public record StoreFact(string Owner, string Entity, string Kind, int Line, string Detail,
    string? Related = null, string? Condition = null, int? Site = null);

public record TableMapping(string Id, string Name, string Entity, string Owner, int Line);
public record TableAccess(string Owner, string Table, string Kind, int Line, string Via, string? Condition, int? Site = null);
public record TableKey(string Child, string Parent, string Property, string Owner, int Line);
public record SaveSite(string Owner, int Line, string Via, string? Condition, int? Site = null);
public record DatabaseLineage(List<TableMapping> Tables, List<TableAccess> Accesses, List<TableKey> Keys,
    List<SaveSite> Saves, int Unmapped)
{
    public static DatabaseLineage Resolve(IReadOnlyList<StoreFact> facts)
    {
        var groups = facts.Where(f => f.Kind == "map").GroupBy(f => f.Entity);
        var tables = new Dictionary<string, TableMapping>();
        foreach (var group in groups)
        {
            // Conflicting mappings can belong to different contexts. Do not choose one.
            if (group.Select(m => m.Detail).Distinct().Count() != 1) continue;
            var map = group.First();
            tables.Add(map.Entity, new(Hash.Of(map.Entity), map.Detail, map.Entity.Split('.', ':').Last(), map.Owner, map.Line));
        }
        var result = new DatabaseLineage(tables.Values.OrderBy(t => t.Name, StringComparer.Ordinal).ToList(), [], [], [], 0);
        int unmapped = 0;
        foreach (var fact in facts)
        {
            if (fact.Kind == "map") continue;
            if (fact.Kind == "save")
            {
                result.Saves.Add(new(fact.Owner, fact.Line, fact.Detail, fact.Condition, fact.Site));
                continue;
            }
            if (!tables.TryGetValue(fact.Entity, out var table))
            {
                if (fact.Kind != "key") unmapped++;
                continue;
            }
            if (fact.Kind == "key")
            {
                if (fact.Related != null && tables.TryGetValue(fact.Related, out var principal))
                    result.Keys.Add(new(table.Id, principal.Id, fact.Detail, fact.Owner, fact.Line));
                continue;
            }
            result.Accesses.Add(new(fact.Owner, table.Id, fact.Kind, fact.Line, fact.Detail, fact.Condition, fact.Site));
        }
        return result with { Unmapped = unmapped };
    }
}
