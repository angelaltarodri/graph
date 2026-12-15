# Reading the map

[Graph](../README.md) / Reading the map

## Reading system architecture

The top card identifies the repository or the project being explored. Lines group cards by role. They do not imply calls or execution order. A single project can expose HTTP routes and register several hosted workers. Select a card to see the source behind the classification.

- **Applications** includes web projects, worker hosts and executables. An executable can be a tool or a probe. A web project with recognized HTTP routes is labeled **Web API**.
- **Libraries** and **Test projects** have their own groups. Route counts belong to the project declaring the handler, including any routes in tests. **Unclassified** covers loose files or unresolved project settings.
- **Registered** means a supported registration appears in the selected project. A worker can be declared in another library. **Declaration only** means no matching registration was recognized in this snapshot. Runtime activation, external wiring and deployments remain unknown.

## Reading functional modules

An **entry point** is an HTTP handler or a resolved method of a registered worker. Each appears in one group. Expand its row to see the source supporting that placement.

- **Inferred modules** use named locations, request handlers or called methods. A method can call a shared service for incidental work, so confirm the intended owner at the source.
- **Route groups** have a controller or URL in common. A similar label on an inferred module does not establish the same responsibility.
- **Needs review** includes conflicting evidence and missing ownership. A worker can have a known registration and still lack a clear functional owner.

Read **Used by → selected module → Uses** from left to right. The same neighbor can appear on both sides. A site is a source location, and a link groups sites in one direction. Choose a neighbor to distinguish direct calls from inferred dispatch. No visible link means the current analysis found none. Open **Tests** for methods that directly call mapped code. Check run results separately.

## What an arrow means

The dark card is the current focus. Read each arrow from its origin toward the arrowhead. Select a card for the declaration, or click the connecting line to inspect the evidence. In compact mode a plus badge shows additional outgoing targets beyond the visible cards. The graph limits depth and shows a single route to each visible node. Open the detail panel to check additional calls, repeated references, and cycles.

| Label | Evidence | Example |
| --- | --- | --- |
| contains | Project organization or a C# declaration | GraphAnalyzer declares Analyze |
| calls | A direct method or constructor call resolved by Roslyn | Analyze calls BindSymbols |
| inferred | One matching MediatR request handler found by static analysis | An endpoint sends a command to a candidate handler |
| possible | Several matching handler implementations | Two registrations could handle the same request |
| tests | A discovered test invokes a source method | MapsOwnCode invokes Analyze |
| depends on | A project or package reference in project XML | Graph.Api references Graph.Core |
| uses | A call resolved to an assembly of a directly referenced package | A syntax tree call resolves to Microsoft.CodeAnalysis.CSharp |

Green dashed edges distinguish test calls. Purple dashed edges identify inferred dispatch. A matching handler can be unreachable at runtime. Controller routes come from HTTP attributes and may omit conventions, middleware or dynamic prefixes. Handler labels can be derived from request or class names. The inspector retains the exact code symbol.

Graph groups supported inline Minimal API handlers by source file. It recognizes direct ASP.NET Core verb mappings with a literal path and lambda on a web application or endpoint route builder. Select the route to inspect the lambda's calls, guards and database access. Dynamic paths, named method groups and route group prefixes are outside this first implementation. Controller attributes can fall back to syntax when framework references are missing. A detected route is evidence of source configuration and does not establish runtime availability.

On desktop, the compact call graph shows up to three incoming and four outgoing neighbors. It favors request links, ordinary callers over tests, and names such as `Ensure` and `Validate` over constructors. This is a display heuristic. Expanding removes the neighbor limits and includes a second outgoing level. Connections to nodes already on the canvas can be omitted from the drawing. Open the inspector for repeated calls and cycles.

**Guard conditions** lists local `if` branches that start with an explicit throw or a call to a member named `Throw`. It does not infer whether enclosing conditions hold, understand all validators or establish business rule coverage.

The map describes static relationships. The order of cards does not indicate timing, concurrency, frequency, or the path taken in a particular run. Multiple methods in a file can participate in unrelated workflows.

![Project references and direct packages in Graph](images/packages.png)

An installed package may be used through extension methods, configuration, generated code, reflection, or an indirect dependency. A missing usage edge alone is insufficient evidence to remove a package. Click **Live** or the project and method counts to see scan diagnostics. Zero warnings only applies to the constructs the analyzer visited.

## Reading business flow

**Business flow** uses code structure, names and selected framework calls to describe a possible path. **Overview** can include a delegated method and one layer of supported validation helpers. **Detailed** keeps one method and its supplied callbacks. Check the displayed method and source line for each step.

- **API endpoint**, **Application**, **Infrastructure**, **Test**, **Test helper** and **Unknown** describe inferred context. Graph uses detected routes, tests in the same class, test project references and naming conventions. A helper may prepare real entities inside a test. Its name alone cannot identify a production entry point.
- **Inferred handler** uses the request type. **Registered implementation** links a call through an interface to a registration in the analyzed code. Several possible targets stay in the inspector. Registrations can be conditional. **Resume** marks a normal continuation in the caller.
- **If invoked** explores one supplied block lambda. **Caller path** continues past the call. These arrows describe two places to inspect. They cannot establish whether, when or how often a callback runs, or whether a transaction commits.

- An amber **Validation** groups checks and their error exits. **Continue** leads to the next step if the checks allow it. Expand the group to inspect the direction of each check. A **Yes** can mean rejection.
- **Data access** links a step to the current model. Inspect the table name, access kind and source. **Save call** locates a request to save changes.
- A delegated validation can offer **Pass** and one or more **Reject** paths. Pass means the helper returned normally. A numbered rejection identifies a throw site in that call. Other calls can still fail.
- The header counts visible cards and decisions, including decisions inside collapsed groups. The throw count includes explicit throws and inferred throwing helpers in the modeled calls. When no throw is modeled, the header shows exits. **Related tests** counts distinct test definitions that directly call the selected step's method. A test result describes a run of the test. The method link cannot tell you which branch it exercised.

## Reading a scenario

Graph evaluates supported conditions against the values you provide. The result describes potential paths in the displayed source, with the same boundaries as Business flow.

| Diagram label | Meaning |
| --- | --- |
| Yes or No | The supplied values resolve a condition. Green indicates the selected answer. A selected answer can lead to a failure. |
| Open | The available evidence leaves alternatives. An amber badge and dashed amber arrows mark an unresolved choice. Loops, switches and callback timing remain open. |
| Possible | At least one path to this step remains. The card keeps its original action, decision or exit styling. An earlier unknown decision or a call outside the model may still prevent it. |
| Excluded | No displayed path reaches this step under the current values. Gray dashed paths stay inspectable. Look for the blocking decision in the side panel. |

The dark card is the selection. A red **Throw** card identifies an exception exit even when its path remains possible. Each arrowhead matches its line. An excluded edge can point to a possible step when a second path enters the same step. The counts describe source decisions and steps. They cannot predict frequencies, count executed tests, establish branch coverage or verify a transaction. A callback and its caller continuation are separate contexts. The caller can remain possible after a rejection in the callback because exception propagation is unknown.

## Reading control flow

Arrows in **Control flow** show possible next steps within the selected method. A decision has labeled alternatives. Several incoming paths can share a continuation, marked **Join**. A purple dashed arrow returns to a loop. **Return**, **Throw** and **End** finish a local path. The branch count includes decisions, switches and loops. Exit counts describe terminal sites, even when several paths share an exit.

**Throw · inferred** identifies a direct call to a synchronous static helper with a simple body ending in an explicit throw. You can inspect the helper. A matching name alone is insufficient. **Inferred handler** and **Possible handler** retain the distinction between one and several potential dispatch targets.

Conditions stay visible after an assignment even when earlier values could rule out an outcome. Following an arrow never supplies inputs, runs the application or establishes which branches executed. Compound conditions are displayed together. A step may contain multiple calls. Their list is for navigation and cannot establish evaluation order inside the expression. Unsupported transfers such as exception regions and jumps can end a path at **Unresolved**. Implicit exceptions, cleanup, asynchronous scheduling, framework pipelines and transaction outcomes require additional evidence.

## Reading database lineage

An operation groups access sites by mapped entity. A table view groups sites by the method containing them. The same mapping or method can occur on both sides. Each count describes distinct entries in that column. Expand a card to see multiple source locations.

| Evidence | What to check |
| --- | --- |
| Read | Graph found a query or navigation access. A deferred query may never execute. |
| Insert, Update, Delete | The code calls a recognized EF Core operation. Inspect its arguments and surrounding control flow. |
| Related insert | A new related object is assigned to an entity or added to a navigation collection. EF tracking and model configuration determine persistence. |
| Possible update | Code assigns a property on a potentially tracked object or its navigation. Tracking settings and later changes can alter the outcome. |
| Conditional | Every displayed site in the group has an enclosing condition or loop. The absence of this label gives no guarantee that a site runs. |
| Save calls | Each line opens a save invocation. Multiple calls can share a transaction. A successful commit requires separate evidence. |
| Foreign keys | A model declaration links a dependent entity to its principal. Open the line to inspect the property. Two tables used by the same method can be unrelated in the model. |

Graph follows up to four calls or single-candidate dispatches from the selected method. It shows one shortest route per reachable method. Competing handlers and test links are excluded from traversal. In table mode, the test switch applies to methods identified as tests. Other helpers in a test project may still appear.

The view uses explicit, unambiguous EF Core mappings from the selected snapshot. The footer counts detected access sites without such a mapping across the whole snapshot. A missing card can also reflect an unsupported pattern, missing project references or a call beyond the depth limit. Raw SQL, schema conventions, database triggers and runtime query results are outside this analysis.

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
