# syncheck (harness branch only)

Checks the play-mode regression harness (`Assets/ClaudeRegression/Editor/*.cs`) without Unity:
a syntax check of each file, then one compilation of all of them against the .NET runtime only,
reporting just the errors that do not depend on Unity or game types (local name clashes such as
CS0136, duplicate members, unassigned locals, calls to the harness's own members with wrong
arguments). Unity and game APIs still have to be checked against their sources by hand.

    dotnet build -c Release ClaudeTools/syncheck -o /tmp/syncheck-bin
    dotnet /tmp/syncheck-bin/syncheck.dll Assets/ClaudeRegression/Editor/*.cs
