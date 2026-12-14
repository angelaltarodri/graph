using Graph.Domain;
using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace Graph.Core.Testing;

public static class TrxReader
{
    public static TestRun Read(string xml, CodeGraph graph, string? fingerprint, string origin)
    {
        using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            MaxCharactersInDocument = 25_000_000
        });
        var doc = XDocument.Load(reader);
        if (doc.Root?.Name.LocalName != "TestRun") throw new ArgumentException("Expected a TRX report.");
        var ns = doc.Root.Name.Namespace;
        var methods = doc.Descendants(ns + "UnitTest").Where(x => x.Attribute("id") != null)
            .ToDictionary(x => (string)x.Attribute("id")!, x => x.Element(ns + "TestMethod"));
        var tests = graph.Nodes.Where(n => n.Kind == "test").ToLookup(n => n.Qualified);
        var results = new List<Result>();
        int unmatched = 0;
        foreach (var item in doc.Descendants(ns + "UnitTestResult"))
        {
            var method = methods.GetValueOrDefault((string?)item.Attribute("testId") ?? "");
            var type = ((string?)method?.Attribute("className") ?? "").Split(',')[0].Replace('+', '.');
            var name = ((string?)method?.Attribute("name") ?? "").Split('(')[0];
            var candidates = tests[type + "." + name].ToArray();
            if (candidates.Length != 1) { unmatched++; continue; }
            var status = (string?)item.Attribute("outcome") switch
            {
                "Passed" => "passed",
                "NotExecuted" or "Skipped" or "Inconclusive" => "skipped",
                _ => "failed"
            };
            TimeSpan.TryParse((string?)item.Attribute("duration"), CultureInfo.InvariantCulture, out var duration);
            var message = item.Descendants(ns + "Message").FirstOrDefault()?.Value;
            results.Add(new(candidates[0].Id, (string?)item.Attribute("testName") ?? name, status,
                Math.Round(duration.TotalMilliseconds, 2), message?[..Math.Min(2000, message.Length)]));
        }
        if (results.Count == 0 && unmatched == 0) throw new ArgumentException("No individual results found.");
        if (!DateTimeOffset.TryParse((string?)doc.Root.Element(ns + "Times")?.Attribute("finish"), out var finish))
            finish = DateTimeOffset.UtcNow;
        return new(Hash.Of(xml), finish, fingerprint, origin, results, unmatched);
    }
}
