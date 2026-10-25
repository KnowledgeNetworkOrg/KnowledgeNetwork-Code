Failures: none

Commands:
- `dotnet build src\KnowledgeNetwork.sln`
- `dotnet test src\tests\KnowledgeNetwork.Orchestration.UnitTests --no-build`
- `dotnet test src\tests\KnowledgeNetwork.Orchestration.IntegrationTests --no-build`
- `npm ci` (from `src/frontend`)
- `npm test`
- `npm run build`
- `npm run lint`
- `npm run test:browser`
- `dotnet build code-analysis\KnowledgeNetwork.AnalysisTester`
- `powershell -NoProfile -ExecutionPolicy Bypass -File clean-test-folders.ps1` (after seeding an old `%TEMP%\kn-tests` folder and an old `%TEMP%\kn-merge-` folder)

Left out: the real-agent integration tests gated by `KN_RUN_AGENT_TESTS=1` (opt-in, real allowance), skipped by the suite; no other suite was left out.

Verify: ran — passed. The dry run listed the seeded `%TEMP%\kn-tests` folder, did not list the `kn-merge-` seed, and deleted nothing (37,206 stale folders / 457.7 MB reported); both suites pass with no `Task.Delay` left in `RunEventHubTests`. The card's planted-bug red run was not performed because this step forbids editing files. No lockfile changed.