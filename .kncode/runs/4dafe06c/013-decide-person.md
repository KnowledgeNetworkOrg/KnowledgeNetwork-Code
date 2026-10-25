Accepted: the changes to WatchedRunStore.cs, both test .csproj files and the two xunit.runner.json files. They are test-only, no other running card touches them, and they make the folder report visible. Keep them, and list them on the pull request as files beyond the card.
▎
▎ In the next Fix, also do R1-7: the five stand-ins in RunCoordinatorTestsBase.StandIns.cs (StoppingWorkspaces, SweepingWorkspaces, TokenWaitingSweep, HeldWorkspaces, RefusingWorkspaces) must have their inner PretendWorkspaces cleaned up when the test ends, through the same hook. You may edit RunCoordinatorTestsBase.StandIns.cs for this.
▎
▎ Do R1-8 (take a copy of the list before disposing).
▎
▎ For R1-9, put the long-path result on the pull request and say how it was measured.
▎
▎ The earlier limits still hold: test code only, and none of the run-engine card's files.