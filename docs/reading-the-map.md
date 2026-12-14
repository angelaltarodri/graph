# Reading the map

[Graph](../README.md) / Reading the map

## What an arrow means

The dark card is the current focus. Read each arrow from its origin toward the arrowhead. Select a card for the declaration, or click the connecting line to inspect the evidence. In compact mode a plus badge shows additional outgoing targets beyond the visible cards. The graph limits depth and shows a single route to each visible node. Open the detail panel to check additional calls, repeated references, and cycles.

| Label | Evidence | Example |
| --- | --- | --- |
| contains | Project organization or a C# declaration | GraphAnalyzer declares Analyze |
| calls | A direct method or constructor call resolved by Roslyn | Analyze calls BindSymbols |
| tests | A discovered test invokes a source method | MapsOwnCode invokes Analyze |
| depends on | A project or package reference in project XML | Graph.Api references Graph.Core |
| uses | A call resolved to an assembly of a directly referenced package | A syntax tree call resolves to Microsoft.CodeAnalysis.CSharp |

Green dashed edges distinguish test calls. The map describes static relationships. The order of cards does not indicate timing, concurrency, frequency, or the path taken in a particular run. Multiple methods in a file can participate in unrelated workflows.

![Project references and direct packages in Graph](images/packages.png)

An installed package may be used through extension methods, configuration, generated code, reflection, or an indirect dependency. A missing usage edge alone is insufficient evidence to remove a package. Click **Live** or the project and method counts to see scan diagnostics. Zero warnings only applies to the constructs the analyzer visited.

## Reading test evidence

A test node represents one discovered method. Multiple parameterized cases can map to that method. The description comes from a display name, an XML summary, or a split method name. The assertion summary recognizes common assertion forms. Read the actual test to determine which business condition it checks.

| State | Meaning |
| --- | --- |
| Passed | All matched cases for that method in the latest matching report passed. |
| Failed | At least one matched case in that report failed or returned an error outcome. |
| Skipped | Some matched cases were skipped, not executed or inconclusive, and none failed. |
| Outdated | The latest linked evidence identifies another source fingerprint and no report matches this version. |
| Unverified | An imported report lacks a confirmed source fingerprint and there is no matching verified report. |
| Not run | No linked case was found in the available report history. |

A passing result describes the cases in the report. A filtered run may omit cases. Assertions can also miss edge conditions. For example, a test expecting a positive total may pass even if a discount is calculated incorrectly. The MVP does not measure branch or requirement coverage.

The source fingerprint spans the analyzed repository. A change to an unrelated C# file can make a previous result outdated. Identical analyzed source in two branches can share evidence. External data, runtime configuration and environment changes are outside this fingerprint. Manual confirmation is a user statement.

## Reading changes

Green indicates additions, amber marks modifications, and a dashed red border marks removals. The target and the base each have their own source viewer. The same edit may affect a file, class, method, and outgoing call at once. Counts describe changed elements, not separate defects. Changes to formatting can affect hashes. A renamed type or changed method signature may appear as a removal paired with an addition.
