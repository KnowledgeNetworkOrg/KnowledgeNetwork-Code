1. I changed nothing. The only failure the check reported is `AgentStepRunnerRunAsyncLimitsTests.RunAsync_AgentTakesLongerThanTheLimit_IsNotCutShort`, a load-sensitive timeout in `Runs/StepRunning` code that this card does not touch; it passes alone and with its whole namespace. The person at pause 5 asked to leave such tests alone and put them on a separate card, so I answered the finding `NOT_FIXED`.

Assumptions: none.

<!-- kncode-findings
{"reports":[],"answers":[{"id":"C0-1","answer":"NotFixed","because":"This is a load-sensitive flaky test in code this card does not touch: the card\u0027s run-engine changes are confined to Runs/LiveUpdates/RunStatusReporter.cs, the merge tail of Runs/Coordination/RunCoordinator.cs and Runs/Coordination/PersonActionResult.cs (plus GitHub/, Settings/, Startup/, controllers and front end). Runs/StepRunning/AgentStepRunner.cs references none of the new types (SharedFileCopies, CardBoards, SettingsRefusal, PickedBranch). The test passes alone (662 ms) and with its whole StepRunning namespace (298 passed) and only fails under full-suite load at the 10-second WaitAsync on AgentStepRunnerRunAsyncLimitsTests.cs:72. The person answered at pause 5 to leave the tests alone, let the run carry on and put the flaky tests on a separate card, so I did not edit it.","duplicateOf":null}]}
-->
