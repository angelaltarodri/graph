using Graph.Domain;
using Graph.Core.Analysis;
using Xunit;

namespace Graph.Tests;

public class LineageTests
{
    // Source-only fixture. The analyzer does not load or run a database provider.
    private const string Model = """
        global using Microsoft.EntityFrameworkCore;
        global using Microsoft.EntityFrameworkCore.Metadata.Builders;
        global using System;
        global using System.Collections.Generic;
        global using System.Linq;
        namespace Microsoft.EntityFrameworkCore {
          public class DbSet<T> : List<T> {
            public void Update(T item) {}
            public DbSet<T> Include<V>(Func<T,V> member) => this;
          }
          public class DbContext { public int SaveChanges() => 1; }
        }
        namespace Microsoft.EntityFrameworkCore.Metadata.Builders {
          public class EntityTypeBuilder<T> {
            public void ToTable(string name, string schema = "") {}
            public EntityTypeBuilder<T> HasOne<P>(Func<T,P> navigation) => this;
            public EntityTypeBuilder<T> WithMany() => this;
            public void HasForeignKey<K>(Func<T,K> field) {}
          }
        }
        namespace App {
          public class Receipt {
            public int Number {get;set;}
            public Stamp Stamp {get;set;}
            public List<Part> Parts {get;} = new();
          }
          public class Stamp { public Receipt Receipt {get;set;} public int ReceiptId {get;set;} }
          public class Part {}
          public class Store : DbContext {
            public DbSet<Receipt> Receipts {get;} = new();
            public DbSet<Stamp> Stamps {get;} = new();
          }
        }
        """;

    private const string Mapping = """
        namespace App;
        class Mapping {
          void Configure(EntityTypeBuilder<Receipt> main, EntityTypeBuilder<Stamp> stamp, EntityTypeBuilder<Part> part) {
            main.ToTable("receipts", "stock");
            stamp.ToTable("stamps");
            part.ToTable("parts");
            stamp.HasOne(s=>s.Receipt).WithMany().HasForeignKey(s=>s.ReceiptId);
          }
        }
        """;

    private const string Operations = """
        namespace App;
        class Actions {
          void Submit(Store db, bool approved, Receipt reference) {
            var unused = new Stamp();
            new List<Part>().Add(new Part());
            var row = new Receipt();
            if (approved) row.Stamp = new Stamp();
            if (!approved) row.Parts.Add(new Part());
            db.Receipts.Add(row);
            db.SaveChanges();
            var confirmed = db.Receipts.Include(r=>r.Stamp).First();
            confirmed.Number = 5;
            db.SaveChanges();
          }
          void Amend(Store db, Receipt row, Stamp old) {
            db.Receipts.Update(row);
            db.Stamps.Remove(old);
          }
        }
        """;

    private readonly Dictionary<string,string> input = new() { ["Model.cs"]=Model, ["Mapping.cs"]=Mapping, ["Actions.cs"]=Operations };
    private readonly GraphAnalyzer analyzer = new();

    [Fact]
    public void SiteOffsetsDisambiguateGuardsWritesAndRepeatedSavesOnOneLine()
    {
        input["Actions.cs"] = """
            namespace App;
            class Actions {
                void Submit(Store db, bool approved) {
                    if (approved) db.Receipts.Add(new Receipt()); db.SaveChanges(); db.SaveChanges();
                }
            }
            """;
        var graph = analyzer.Analyze(input);
        var owner = graph.Nodes.Single(n => n.Name == "Submit").Id;
        var data = DatabaseLineage.Resolve(graph.Store);
        var flow = ControlFlowReader.Read(graph, input, owner);
        FlowStep At(int? site) => Assert.Single(flow.Steps, s => site >= s.StartOffset && site < s.EndOffset);
        var write = At(Assert.Single(data.Accesses).Site);
        Assert.Equal("action", write.Kind);
        Assert.Equal(write.Id, flow.Steps.Single(s => s.Kind == "decision").Branches.First().To);
        Assert.Equal(2, data.Saves.Count);
        Assert.NotEqual(At(data.Saves[0].Site).Id, At(data.Saves[1].Site).Id);
    }

    [Fact]
    public void SeparatesRelatedWritesQueriesForeignKeysAndSaveSites()
    {
        var graph = analyzer.Analyze(input);
        var view = DatabaseLineage.Resolve(graph.Store);
        var submit = graph.Nodes.Single(n => n.Name == "Submit");
        var tables = view.Tables.ToDictionary(t => t.Name);
        var writes = view.Accesses.Where(a => a.Owner == submit.Id && a.Kind is "insert" or "related").ToList();
        Assert.Equal(3, writes.Count);
        Assert.Contains(writes, a => a.Kind == "insert" && a.Table == tables["stock.receipts"].Id && a.Line == 9);
        Assert.Contains(writes, a => a.Kind == "related" && a.Table == tables["stamps"].Id && a.Condition == "approved");
        Assert.Contains(writes, a => a.Kind == "related" && a.Table == tables["parts"].Id && a.Condition == "!approved");
        Assert.Equal(2, view.Accesses.Count(a => a.Kind == "read"));
        Assert.Single(view.Accesses, a => a.Kind == "tracked" && a.Line == 12);
        Assert.Single(view.Accesses, a => a.Kind == "update");
        Assert.Single(view.Accesses, a => a.Kind == "delete");
        Assert.Equal([10,13], view.Saves.Select(s => s.Line));
        var key = Assert.Single(view.Keys);
        Assert.Equal(tables["stamps"].Id, key.Child);
        Assert.Equal(tables["stock.receipts"].Id, key.Parent);
        Assert.Equal("ReceiptId", key.Property);
        Assert.Equal(0, view.Unmapped);
    }

    [Fact]
    public void DistinguishesEditingALoadedNavigationFromReadingAnUntrackedCopy()
    {
        input["Model.cs"] = Model.Replace("public DbSet<T> Include", "public DbSet<T> AsNoTracking() => this; public DbSet<T> Include");
        input["Actions.cs"] = Operations.Replace("confirmed.Number = 5;", """
            confirmed.Stamp.ReceiptId = 5;
            var preview = db.Receipts.AsNoTracking().First();
            preview.Stamp.ReceiptId = 6;
            """);
        var view = DatabaseLineage.Resolve(analyzer.Analyze(input).Store);
        Assert.Equal(view.Tables.Single(t=>t.Name=="stamps").Id, Assert.Single(view.Accesses,a=>a.Kind=="tracked").Table);
    }

    [Fact]
    public void KeepsQueryPredicatesAndMaterializedListsSeparateFromConditionalWrites()
    {
        input["Actions.cs"] = """
            namespace App;
            class Actions {
              void Check(Store db, Receipt row) {
                if (db.Receipts.Any()) db.Receipts.ToList().Add(row);
                else db.Receipts.Add(row);
                foreach (var item in db.Receipts.ToList()) db.Receipts.Update(item);
              }
            }
            """;
        var view = DatabaseLineage.Resolve(analyzer.Analyze(input).Store);
        Assert.Equal(2, view.Accesses.Count(a => a.Kind == "read" && a.Condition == null));
        Assert.Single(view.Accesses, a => a.Kind == "read" && a.Condition == "db.Receipts.Any()");
        Assert.Equal("!(db.Receipts.Any())", Assert.Single(view.Accesses, a => a.Kind == "insert").Condition);
        Assert.Equal("for each item in db.Receipts.ToList()", Assert.Single(view.Accesses, a => a.Kind == "update").Condition);
    }

    [Fact]
    public void RecognizesNullSuppressedNavigationProjections()
    {
        input["Actions.cs"] = Operations.Replace("var unused = new Stamp();",
            "var known = db.Receipts.Select(x => x.Stamp!).ToList();");
        var view = DatabaseLineage.Resolve(analyzer.Analyze(input).Store);
        var stamp = view.Tables.Single(t => t.Name == "stamps");
        Assert.Contains(view.Accesses, a => a.Kind == "read" && a.Via == "Select · Stamp" && a.Table == stamp.Id);
    }

    [Fact]
    public void ChangesBindingsAfterMappingEditsAndKeepsIncrementalParity()
    {
        var session = new AnalysisSession();
        analyzer.Analyze(input, session: session);
        input["Mapping.cs"] = Mapping.Replace("receipts", "inbound");
        var updated = analyzer.Analyze(input, session: session);
        Assert.True(session.ReusedFiles > 0);
        Assert.Equal(analyzer.Analyze(input).Store.ToArray(),updated.Store.ToArray());
        var lineage = DatabaseLineage.Resolve(updated.Store);
        var renamed = lineage.Tables.Single(t => t.Name == "stock.inbound");
        Assert.Contains(lineage.Accesses, a => a.Table == renamed.Id && a.Kind == "insert");
        input["Actions.cs"] = Operations.Replace("db.Stamps.Remove(old);", "");
        updated = analyzer.Analyze(input, session: session);
        Assert.Equal(analyzer.Analyze(input).Store.ToArray(),updated.Store.ToArray());
        Assert.DoesNotContain(updated.Store, f=> f.Kind=="delete");
    }

    [Fact]
    public void NeverPicksBetweenConflictingMappingsOrGuessesFromPropertyNames()
    {
        input["Mapping.cs"] = Mapping.Replace("stamp.ToTable(\"stamps\");","stamp.ToTable(\"one\"); stamp.ToTable(\"two\");")
            .Replace("part.ToTable(\"parts\");","");
        var view = DatabaseLineage.Resolve(analyzer.Analyze(input).Store);
        Assert.Equal("stock.receipts",Assert.Single(view.Tables).Name);
        Assert.True(view.Unmapped>0);
        Assert.Empty(view.Keys);
    }
}
