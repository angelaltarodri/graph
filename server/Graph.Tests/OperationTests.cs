using Graph.Core.Analysis;
using Graph.Domain;
using Xunit;

namespace Graph.Tests;

public class OperationTests
{
    const string Contracts = """
        namespace Microsoft.Extensions.DependencyInjection {
            static class ServiceCollectionServiceExtensions {
                public static void AddScoped<T,U>(this Registry r) {}
            }
            class Registry {}
        }
        namespace Xunit { static class Assert { public static void True(bool value) {} } }
        namespace Microsoft.AspNetCore.Identity {
            class UserManager<T> {
                public bool CreateAsync(T item, string password) => true;
                public bool AddToRoleAsync(T item, string role) => true;
            }
        }
        namespace Microsoft.AspNetCore.Mvc {
            class ControllerBase { protected int Created() => 201; protected int BadRequest() => 400; }
        }
        """;

    static ControlFlow Read(CodeGraph graph, Dictionary<string,string> files, string name) =>
        ControlFlowReader.Read(graph, files, graph.Nodes.Single(n=>n.Name == name).Id);

    [Theory]
    [InlineData("Billing", "Charge")]
    [InlineData("Shipping", "Schedule")]
    public void ResolvesExactOverloadAndRechecksRegistrationAcrossEdits(string area, string verb)
    {
        var files = new Dictionary<string,string> {
            ["Contracts.cs"] = Contracts,
            ["Modules/"+area+"/Logic.cs"] = $$"""
                interface IPort { void {{verb}}(int id); void {{verb}}(string key); }
                class Service : IPort { public void {{verb}}(int id) {} public void {{verb}}(string key) {} }
                class Alternative : IPort { public void {{verb}}(int id) {} public void {{verb}}(string key) {} }
                class Entry { void Submit(IPort port) { port.{{verb}}(1); } }
                """,
            ["Setup.cs"] = """
                using Microsoft.Extensions.DependencyInjection;
                class Setup { void Wire(Registry r) { r.AddScoped<IPort,Service>(); } }
                """
        };
        var analyzer = new GraphAnalyzer();
        var session = new AnalysisSession();
        var before = analyzer.Analyze(files, session:session);
        var call = Assert.Single(Read(before,files,"Submit").Steps.SelectMany(s=>s.Calls),c=>c.Kind=="implementation");
        Assert.True(call.Primary);
        Assert.Contains("Service."+verb+"(System.Int32)", call.Target);
        Assert.Equal(2,call.RegistrationLine);
        Assert.Contains("Wire",call.Registration);
        files["Setup.cs"] = files["Setup.cs"].Replace("Service>();", "Service>(); r.AddScoped<IPort,Alternative>();");
        var changed = analyzer.Analyze(files,session:session);
        var choices = Read(changed,files,"Submit").Steps.SelectMany(s=>s.Calls);
        Assert.DoesNotContain(choices,c=>c.Kind=="implementation");
        Assert.Equal(2,choices.Count(c=>c.Kind=="possibleImplementation"));
        Assert.Equal(analyzer.Analyze(files).Bindings.ToArray(),changed.Bindings.ToArray());
        files["Setup.cs"]=files["Setup.cs"].Replace("r.AddScoped<IPort,Service>(); r.AddScoped<IPort,Alternative>();","");
        Assert.Empty(analyzer.Analyze(files,session:session).Bindings);
    }

    [Fact]
    public void DistinguishesFrameworkSymbolsAndKeepsCallbackSeparate()
    {
        var files = new Dictionary<string,string> {
            ["Library.cs"]=Contracts,
            ["Flow.cs"]="""
                using Xunit;
                using Microsoft.AspNetCore.Identity;
                class ActionController : Microsoft.AspNetCore.Mvc.ControllerBase {
                    int Submit(UserManager<string> store, bool enabled) {
                        if (!enabled) return BadRequest();
                        Run(() => {
                            var created = store.CreateAsync("a","b");
                            Assert.True(created);
                            var assigned = store.AddToRoleAsync("a","c");
                            Assert.True(assigned);
                        });
                        return Created();
                    }
                    void Run(Action action) => action();
                    void Lookalike() { True(true); }
                    void True(bool value) {}
                }
                """
        };
        var graph=new GraphAnalyzer().Analyze(files);
        var outer=Read(graph,files,"Submit");
        Assert.Contains(outer.Steps,s=>s.Hint?.Title=="Return HTTP 400 Bad Request");
        Assert.Contains(outer.Steps,s=>s.Hint?.Title=="Return HTTP 201 Created");
        Assert.DoesNotContain(outer.Steps,s=>s.Hint?.Role=="identity");
        var child=Assert.Single(outer.Steps,s=>s.Callback!=null).Callback!;
        Assert.Contains(child.Steps,s=>s.Hint?.Title=="Create user with password");
        Assert.Contains(child.Steps,s=>s.Hint?.Title=="Assign role to user");
        Assert.Equal(2,child.Steps.Count(s=>s.Hint?.Role=="assertion"));
        Assert.DoesNotContain(Read(graph,files,"Lookalike").Steps,s=>s.Hint?.Role=="assertion");
    }
}
