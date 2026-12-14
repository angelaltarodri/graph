# Use cases

## Onboard a developer

Start with a reported behavior. Search for a related method, inspect incoming calls and open the line behind the arrow. The developer should be able to name the first file to inspect and identify any step that Graph cannot connect.

## Review a change

Choose a target and base, inspect modified behavior and added or removed tests, then check the report fingerprint. A missing link is a question for the reviewer. It cannot establish that the behavior is untested.

## Evaluate a package

Find a package and inspect declaring projects and linked calls. Before removing it, check configuration, extension methods and dynamic registration. A zero usage count is insufficient evidence for removal.

## Investigate a business incident

Longer-term example: a duplicated delivery may increment inventory twice. Follow the event, consumer and confirmed writes. Distinguish the scenario predicted by a model from a controlled test result. See [failure analysis](../work/GRAPH-008.md).
