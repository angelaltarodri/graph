# User guide

[Graph](../README.md) / User guide

## Explore system architecture

On first launch, Graph opens its own backend in **Map → System architecture**. You can return to this view from the diagram selector. A saved link opens its original view.

![Graph showing its API, three libraries and test project](images/architecture.png)

1. Select **Graph.Api**. In **Source evidence**, open **Web SDK** to see the project declaration or **Top-level statements** for the first startup statement. Press **Esc** to return.
2. Under **HTTP routes**, filter by route or method. Select **GET /api/{repo}/view** to open its **Business flow**. The list shows up to 20 matching entries. Use the browser Back button to return to the map.
3. Select a library and choose **Structure** to explore its files. In a test project the count represents discovered test methods. Open **Tests** for results.
4. In a project with background services, choose **Explore workers** or search by type in **Find a project or worker**. Select a worker to inspect its registration and declaration separately. If an entry method resolves, open **Call graph** or **Business flow**. **All projects** returns to the host project.
5. Use **Copy view link** to keep the current project or worker, filters and diagram position. If an older saved snapshot lacks hosting evidence, select the working directory or a Git revision for a fresh analysis.

See [how to interpret the groups](reading-the-map.md#reading-system-architecture) before using the map to plan a change.

## Explore functional modules

On **System architecture**, choose **Explore modules** on a project with routes or registered services. Alternatively, choose **Functional modules** in the diagram selector. With no eligible selection Graph prefers a Web API. Use **All projects** to change the project.

![Graph showing four functional modules and three directional connections](images/modules.png)

1. Search by module name, route, action or handler. Select **Analysis** in Graph. The center shows the selected module. **Used by** lists callers and **Uses** lists targets.
2. Select **Navigation** under **Uses**. Choose a caller line to see the call or the target to read its definition. Press **Esc** to return. **Explore Navigation** switches focus. **Connections** on the overview also opens these source sites directly.
3. Choose **Entry points**, then filter for `/view` in **Analysis**. Expand the row with its chevron to inspect the grouping evidence. Click the route itself to open **Business flow**. Browser Back returns to the filtered list.
4. Choose **Tests** for direct test callers. Select a test to inspect its source. Use **Copy view link** to bookmark the selection. See [reading functional modules](reading-the-map.md#reading-functional-modules) for limits and uncertain groups.

![Two calls from Analysis into Navigation with source locations](images/module-links.png)

## Follow a real call

![Graph analyzing its own C# code](images/map.png)

1. On **Map**, choose **Call graph**. Press **⌘ K** or **Ctrl K**, search for `Analyze`, and select `Analyze()` in GraphAnalyzer.
2. Select the **calls** label between **Analyze** and **BindSymbols**. Open the indicated line. This is the call site inside the analyzer.
3. Close the viewer with **Esc**. Select the **BindSymbols** card and choose **View source** to see the definition instead.
4. Choose **Focus** to redraw the map around that method. The back arrow beside the file name returns to the previous focus. Drag or scroll to pan. Hold **Shift** while scrolling to move horizontally. Hold **⌘** or **Ctrl** while scrolling to zoom around the pointer. A two-axis trackpad pans in both directions. Use **Fit to view** for an overview. The crosshair on a card changes focus directly.
5. Use **Expand graph** to reveal more branches. Scroll down for additional rows. Choose **Compact view** to return. When the same method is called several times, its connection in the inspector includes a button for each line.

![Details for the central method](images/detail.png)

For the physical layout, choose **Structure** or select a project, folder, file, or type in the explorer. For package usage, choose **Dependencies** and inspect Graph.Core. Search for `Microsoft.CodeAnalysis.CSharp` and select the package to see resolved uses.

## Start with an API operation

![Graph showing its own repository view route and the calls inside its handler](images/entry-points.png)

1. Open **Entry points** and expand a controller or a Minimal API source file. In Graph itself, choose **Analysis/Endpoints.cs** and **GET /api/{repo}/view**. Follow **OpenRepository.Handle** to see how Graph opens a version. The search box also accepts a route, a method name, a qualified symbol or a generated label. Choose **Files** for the project tree.
2. Read the desktop call graph from left to right. The dark card is the focus. The incoming column can contain callers and tests. The outgoing column shows selected targets. Counts such as **4 of 16** indicate how many distinct neighbors are currently visible. Compact mode on a phone uses a vertical layout.
3. A purple **inferred** link identifies a possible request-to-handler route through MediatR. Click the label to see the evidence, then the source line. Check registrations separately. Multiple candidates are marked **possible**.
4. Select the handler. Check its declaring class and method in the side panel. **Filter connections** narrows large lists by name, path or relationship. Choose a connection to follow it, or a line number to inspect the caller.
5. When available, expand **Guard conditions**. Filter by a field, condition or action. Click a result to open the exact branch. Inspect the surrounding conditions to see which inputs reach it. A helper named `Throw` may have its own logic.

## Navigate a diagram

Place the pointer over a diagram. Use the wheel to move vertically, Shift + wheel to move horizontally, or a two-axis trackpad to move in both directions. Drag the background to pan. Hold **⌘** or **Ctrl** and scroll to zoom, or pinch. Use the same modifier with **+**, **−** or **0** over the diagram for keyboard zoom or actual size. If a system gesture intercepts the input, use the diagram buttons. Click the percentage for actual size or **Fit to view** for an overview. In **Database lineage**, these controls apply to the read/write diagram. Evidence and filters keep their text size.

## Reopen a view

Graph updates the browser address as you navigate. Bookmark the address, reload it, or paste it into another tab on the same installation. Use the browser's Back and Forward buttons for changes of repository, version, page, diagram, focus, selection, table, detail level or source. Moving the camera, following individual steps and typing update the current entry. The inspector's **Back** retraces individual steps during the current exploration.

Use **Copy view link** in the top bar to choose a version.

- **Live link** follows the selected branch. From a commit or saved snapshot, it opens the working directory. A changed flow can reopen at the first step. If the linked source moved or changed, select its current line.
- **Snapshot link** opens the saved version, including the saved baseline when comparing. Use it for a review that should point to the same evidence later. The source snapshot must remain in the local catalog. Reports and notes are separate records and can still change.

Links can preserve a selected card, open source and line, searches, filters, expanded checks, a table or access group, and the diagram position and zoom. They contain searches and branch names. Review the address before sharing it. The link does not export a repository, note, test report or source file. It cannot start a test, import a report or save edits.

## Read a business flow

Select a method or HTTP action on **Map** and choose **Business flow**. On a small screen, use the view menu. Start with an **API endpoint** when investigating what the application does. Search results put **Tests & helpers** in a separate section. A **Test helper** can create a record to arrange a test. The banner above that diagram explains its role.

**Overview** can follow a controller into a handler or registered service. Read the method name under **Step details** to see where a card came from. For a registered implementation, use **View registration** to check the mapping. **Detailed** opens the selected method with all groups expanded. Use browser Back to return to the original overview. **Follow a call** lets you open an individual method and return with the arrow beside its title.

When a **Validation** card has a **Pass** arrow, follow it to see what happens if the helper returns normally. Follow **Reject** to inspect a throw in the helper. In **Validation checks**, select a condition or **Expand checks** to see the individual decisions. Use **View validation call** to return to the caller and **Collapse checks** to restore the summary. Large checks and checks with a recognized write may already be expanded.

A **Detailed** view can show fewer decisions than **Overview** because it stays in one method. Look for decisions inside individual field assignments, including a missing value that can stop object creation. Open **Scenario Explorer** from **Overview** to try an input or assumption across the modeled checks. A link saved before the flow changed may reopen at the beginning to avoid selecting an unrelated step.

![Business flow with a shipping decision, optional delivery and common invoice insert](images/business-flow.png)

1. Start with the main decisions. In this example **Yes** assigns a delivery and **No** bypasses that step. Both paths reach the invoice insert. Hover or focus an answer to trace its arrow and highlight both ends. Click it to go to the destination. Red arrows lead to explicit or inferred throws.
2. Select a grouped card. Read **Inside this group**, choose a specific step or select **Expand group** to reveal the checks and exits. **Collapse group** restores the summary. Search for a phrase or line such as `L41` to locate a step inside a group.
3. Select an individual step to read the **Source expression** behind its caption. Choose **View source** to open the line in context. Click a **Data access** row to check a table operation. Select **Related tests** in the inspector or the test count above the diagram to see method-level tests, their report status and links to their definitions.
4. At **Callback supplied**, choose **If invoked** to explore the supplied body or **Caller path** to follow the enclosing code. The diagram leaves callback timing open. Switch to **Control flow** to check the statements in the owning method. A callback appears at the call that receives it.

For example, **Find matching station** can represent `station = await query.FirstOrDefaultAsync(token)`. The method takes the first match or returns the default value. An immediate null check can read **Station not found?**. **Load nearby stations** can represent `ToListAsync`. At **Any nearby stations left to process?**, **Yes** enters the loop body and **No** continues after the loop. Search for either the caption or a method such as `FirstOrDefaultAsync`.

See [how to interpret a summary](reading-the-map.md#reading-business-flow) before using it to assess a change.

## Explore a scenario

Open **Business flow** for an operation and click **Scenario Explorer** above the diagram. Graph expands grouped checks for the duration of the scenario. You can try values without running the inspected application.

![An order with shipping turned off skips the delivery assignment and still reaches the invoice insert](images/scenario.png)

1. In **Inputs**, set a parameter or a nested field. In the illustrated Orders example, set **Ship** to **False**. **Assign delivery** becomes excluded. Both outcomes of the shipping decision can still reach **Add to invoices**. Try **True**, then **Unknown**.
2. Use **Assumptions** for values outside the request, such as the current category of a stored record or the answer to a uniqueness check. Select a suggested literal when available. No database lookup occurs.
3. **Unknown** leaves a value unspecified. **Null** models an explicit missing value. **Present** means an object is available. A nested value implies a present parent. Choosing **Null** clears the nested entries. Text fields also support **Empty**. Use a dot in decimal numbers. An invalid number stays unknown.
4. Use **Decisions** to see the reasoning. The counters filter resolved decisions, open decisions or all excluded steps. Select a result to see the step in context. **Go to decision** returns from an excluded step to a condition that ruled it out. **View rule** opens a supported helper. **View source** opens the exact step.
5. Use **Edit scenario** to change assumptions. **Reset** clears the current values. **Exit scenario** restores the grouped diagram. A possible save or success response does not establish execution. See the [scenario legend](reading-the-map.md#reading-a-scenario).

### Reopen a scenario

Use fictional examples. By default the address contains a reference to the scenario values in this browser's local storage. Graph keeps up to 120 recent value sets across flows. Missing, cleared or incompatible references reopen without the old values. **Manage saved values** in the panel can remove the saved sets for this version of the flow. Resetting the current view leaves earlier links available.

For another browser with access to the same Graph installation, open **Copy view link** and explicitly check **Include scenario values in links**. These links put the sample values in the URL. Anyone with the URL or access to browser history can read them. Clearing local storage cannot retract exported links. Choose **Snapshot link** to pin the source.

## Follow control flow

Select a method or HTTP action on **Map** and choose **Control flow** in the toolbar, view menu or method details. On Graph itself, open **Analysis/Endpoints.cs → GET /api/{repo}/view** and follow the call to **Open repository**. Each view shows one method.

![A delivery is optional and both paths reach the same insert in the Orders fixture](images/control-flow.png)

1. Choose **Start** to jump to the first step. Click a card to inspect it. The selected step is dark green. Use **View source** to open its original line and **Esc** to return.
2. Under **Follow a path**, choose an outcome or click its label on the diagram. In the example above, **Yes** creates a delivery. **No** skips to the invoice insert. Both paths reach the same **Join**. **Back** retraces the steps you selected.
3. Search **Find a step** for an identifier, a phrase or a line such as `L46`. Use Enter or Shift + Enter to move between matches. Searching keeps the surrounding branches visible.
4. Under **Follow a call**, select a helper or an **Inferred handler**. The arrow beside the method name takes you back to the calling step. **Call graph** shows its neighborhood.
5. Check **Partial** warnings and open the source for unresolved steps. Older snapshots may lack precise call sites. Reopen the working directory or Git revision to refresh them.

Following a path is a manual exploration of source structure. Read the [control flow legend](reading-the-map.md#reading-control-flow) for the limits of this view.

## Explore database lineage

Choose a repository that configures tables with EF Core `ToTable`. Graph itself uses SQLite commands, so its own workspace shows an empty lineage view. If you opened a snapshot created before this feature, select **Working directory** or a Git revision to analyze the source again.

![The example Orders endpoint reads customers and may insert an invoice and a related delivery](images/lineage.png)

1. In **Entry points**, select an operation such as **Orders → POST Add** in the example. Choose **Database lineage** in the map toolbar. You can also open it from a method's details.
2. Read **Reads** on the left and **Writes** on the right. A table can appear on both sides. Leave **Follow calls and inferred dispatch** checked to include handlers and helpers. Clear it to isolate the selected method. **Show more** reveals additional entries.
3. Select **deliveries** under **Writes**. In **Evidence**, check the condition beside **Related insert**. Open a line number to see where the object is created. Press **Esc** to return. A line under **Save calls** opens the save site. Use **Show all** to restore the full list of access sites.
4. Choose **Explore table** to see all detected **Writers** and **Readers** for that mapping. Use **Include test methods** to add discovered tests. To start directly with another table, choose **Browse tables** and search by table or entity name.
5. Open **Foreign keys** to inspect declared relationships. Select the line beside a key to check its configuration or a table name to follow it. **View mapping** opens the table declaration. Select a writer or reader and choose **Call graph** to investigate its callers.

The [lineage legend](reading-the-map.md#reading-database-lineage) explains conditional writes, missing tables and the limits of the analysis.

## Add projects and notes

Click the workspace name next to the Graph logo, then **New** to create a workspace. Enter its name and use **Add repository** to enter the absolute path of a local repository. The plus sign beside the repository selector adds another folder to the same workspace. Use the selector to switch between repositories.

A repository can contain multiple projects. Each repository has a separate graph and test history. You can inspect projects that reference each other within the selected repository.

Select any card to open its details. Under **Note**, supply a custom label or business context and choose **Save**. The label appears on the map and in search. Notes survive rescans and are local to that repository. If the item changes, review the warning before saving the note again. Clear both fields and save to restore the generated label.

Notes stay in your local catalog. Graph has no user accounts. Anyone using the same instance or opening a copy of the catalog can read them. See [Local data lifecycle](architecture/data-lifecycle.md) for retention and identity details.

## Choose what Graph analyzes

Open **Analysis profile** at the bottom of the sidebar. The button shows the current profile name. Select a profile and choose **Apply and analyze**. Graph saves this preference for the repository and opens the working directory. Future branch and commit scans use the same selection. Older snapshots keep their original scope.

| Profile | Files selected |
| --- | --- |
| Application & tests | Includes application and test sources. Start here to explore test evidence. |
| Application | Skips conventional test paths and files ending in `Tests.cs`. Unusual naming can leave some tests visible. |
| Custom | Starts with application and tests. Enter files or directories to exclude, one repository-relative path per line, such as `tools` or `src/Legacy`. Omit wildcards and parent directories. |

All profiles skip migration directories and EF model snapshots. The **Tests** switch on the map only changes what you see. Changing the profile can change the source fingerprint used to match test results. Use the same profile on both sides of a comparison.

Click **Live** or the project and method counts to open **Local analysis**. Check whether Graph used a saved snapshot, an incremental update or a full scan. New analyses show file reuse counts. Check the input size, analysis time, stored snapshot size, server memory at return and any unresolved calls. Memory at return can differ from peak memory. The Tests and Compare lists show up to 100 rows at first. Use **Show more tests** or **Show more changes** to continue.

## Check what a test verifies

![Test details showing an English description, assertion categories, execution records, and linked calls](images/test-detail.png)

1. Open **Tests**. Select **Links calls across Graph projects** in the Graph repository.
2. Read **Detected assertions** for the checks Graph recognizes. Look at **Test results** for the tested version, time, and individual outcomes. Use **History** on the Tests page for report-level counts and unmatched results.
3. Select **View source** to check the exact assertions. Local code offers editor links for VS Code and Rider if the corresponding URL handlers are installed. For matching commits with a supported GitHub origin, the viewer also offers a GitHub link.
4. Choose **Focus** to see the test's calls on the map. Turn the **Tests** switch off when exploring production methods alone.

### Generate or import results

For Graph itself, run `./graph test` in another terminal. The launcher also accepts an absolute path to a trusted .NET repository. Open that repository's working directory in the UI to pick up the stamped reports. If the details panel has stayed open, save the note and refresh.

For an existing report, select the appropriate version first. Choose **Tests → Import TRX**. Select the report and confirm the version only if you know that the tested sources match. Otherwise leave the checkbox clear. The report remains visible as unverified. Review unmatched counts after importing.

## Compare two versions

![Graph comparing an earlier revision with the working directory](images/compare.png)

1. Choose the target using the version dropdown next to the branch icon. **Working directory** includes edits you have not committed.
2. Open **Compare** and choose a baseline. Select a branch, recent commit, or saved snapshot. The left side is the base and the right side is the target. Reading a Git revision leaves the checkout unchanged.
3. Filter by change type or search for a method or test. Select a changed item and use **View previous source** when available. Removed items open from the base.
4. Choose **Focus** to inspect the surrounding graph with colored change borders. Select **Changes** to return to the comparison.

For a folder without Git, let Graph scan once, edit a C# file, and wait for the refreshed map. The first snapshot becomes available as a baseline. A new installation starts with its own snapshot history.

See [Reading the map](reading-the-map.md) for the meaning and limits of these results.
