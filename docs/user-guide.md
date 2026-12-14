# User guide

[Graph](../README.md) / User guide

## Follow a real call

Graph opens on its own C# analyzer. The three projects are the API, the analysis library, and the test suite.

![Graph analyzing its own C# code](images/map.png)

1. On **Map**, choose **Call graph**. Press **⌘ K** or **Ctrl K**, search for `Analyze`, and select `Analyze()` in GraphAnalyzer.
2. Select the **calls** label between **Analyze** and **BindSymbols**. Open the indicated line. This is the call site inside the analyzer.
3. Close the viewer with **Esc**. Select the **BindSymbols** card and choose **View source** to see the definition instead.
4. Choose **Focus** to redraw the map around that method. The back arrow beside the file name returns to the previous focus. Drag the canvas to pan. Scroll or use the zoom controls. The crosshair on a card changes focus directly.
5. Use **Expand graph** to show more branches. The compact map emphasizes a small neighborhood. The detail panel lists the recorded connections, including repeated calls from different lines.

![Details for the central method](images/detail.png)

For the physical layout, choose **Structure** or select a project, folder, file, or type in the explorer. For package usage, choose **Dependencies** and inspect Graph.Core. Search for `Microsoft.CodeAnalysis.CSharp` and select the package to see resolved uses.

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

Click **Live** or the project and method counts to open **Local analysis**. Check the input size, analysis time, stored snapshot size, server memory at return, and any unresolved calls. Memory at return can differ from peak memory. The Tests and Compare lists show up to 100 rows at first. Use **Show more tests** or **Show more changes** to continue.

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
