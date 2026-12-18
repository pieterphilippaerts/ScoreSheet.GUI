# ScoreSheet regression tests

Open [PieterP.ScoreSheet.Tests.sln](PieterP.ScoreSheet.Tests.sln) in Visual Studio on Windows. The solution targets .NET Framework 4.8 and uses MSTest. It includes the existing CSV tests under `src/gui` unchanged. The production solution does not depend on these projects.

## Running locally

From the repository root with the .NET Framework 4.8 targeting pack and Windows desktop build tools installed, build the solution with the following command.

```powershell
dotnet build src/tests/PieterP.ScoreSheet.Tests.sln
```

The following commands are for manual use. In order, they run the fast checks, just the archived match workflows, or the whole suite with coverage.

```powershell
dotnet test src/tests/PieterP.ScoreSheet.Tests.sln --no-build --filter "TestCategory!=Season27&TestCategory!=Autosave&TestCategory!=Desktop"
dotnet test src/tests/PieterP.ScoreSheet.IntegrationTests --no-build --filter "TestCategory=Season27"
dotnet test src/tests/PieterP.ScoreSheet.Tests.sln --no-build --collect:"XPlat Code Coverage"
```

The WPF tests create controls on an STA thread without launching ScoreSheet or opening printer dialogs. Rendering tests isolate WPF application resources in a temporary AppDomain. They switch both score grids between adult and youth fixtures and use a small test template with the production export service. They reopen XPS and PDF files to check page structure and dimensions. The XPS checks also read the page text. These checks do not compare the visual layout of official forms.

## FlaUI desktop tests

Run the following command from the repository root in an unlocked interactive Windows session. These tests use the mouse and keyboard. Leave the desktop alone while they run. The settings file opts the test process into desktop automation. Without that opt-in the desktop tests report inconclusive.

```powershell
dotnet test src/tests/PieterP.ScoreSheet.UITests --settings src/tests/PieterP.ScoreSheet.UITests/Desktop.runsettings --filter "TestCategory=Desktop"
```

[DesktopSubmissionTests](PieterP.ScoreSheet.UITests/DesktopSubmissionTests.cs) uses FlaUI UIA3. Each test opens its own [offline host](PieterP.ScoreSheet.DesktopHost/Program.cs) with an isolated temporary database. The host loads ScoreSheet's compiled WPF resources, CompetitiveMatch view, FastMatches grid and SelectMatchesPanel. It supplies the surrounding toolbar, validation confirmation dialog and readouts for the captured upload. The fixture lacks names and rankings so the actual selection wizard asks for confirmation. MatchUploader and CsvExporter send results to the in-memory connector. No TabT account is needed.

The cases cover protected match fields, editing player numbers, entering the final set with Tab, correcting a deuce score, deselecting a match, declining validation and retrying a rejected upload. The CSV check includes season 28, both lineups and all sixteen games.

The host runs its own WPF application and loads ScoreSheet themes and player controls through [HostResources.xaml](PieterP.ScoreSheet.DesktopHost/HostResources.xaml). This avoids the launcher, background services and production profiles. These tests do not exercise normal startup or the main window's menu commands. For reference, the production launcher passes `launched` to `scoresheet.exe`. The test driver starts only the host.

## Project map

| Project suffix | Checks |
| --- | --- |
| TestInfrastructure | Disposable profile, clock, manual timer, offline connector, fixture reader and match builder |
| Shared.Tests | Service scopes across awaits, disposal, reactive cells, notifications and logging |
| Model.Tests | Match storage, file locks, damaged files, profiles, calendar indexes, byes, handicaps, regional rules and MIME types |
| ViewModels.Tests | Ten match systems, point and set rules, walkovers, forfeits, cup completion, lineup and official validation, backup recovery, JSON, CSV snapshot and print templates |
| Connector.Tests | Download retry limits and single-attempt uploads |
| IntegrationTests | Season replay, offline WCF responses, club and roster updates, match-day startup, autosave, uploads and persistence |
| UITests | WPF team form, score grids, week labels, print measurements, XPS and PDF export, opt-in FlaUI workflows |
| DesktopHost | Offline WPF executable for the desktop tests |

## Result submission

[SeasonUpdateTests](PieterP.ScoreSheet.IntegrationTests/SeasonUpdateTests.cs) uses a synthetic competition with active season 28, previous season 27 and selectable historical season 26. It checks the stored season before and after reopening a profile, the official match directory and the season field submitted to the offline connector. A failed season lookup or cancelled refresh must preserve the previous season. Keep the synthetic active season different from the application's default when updating the fixtures.

[ResultSubmissionTests](PieterP.ScoreSheet.IntegrationTests/ResultSubmissionTests.cs) contains independently written CSV expectations for a five-game youth match with doubles and a sixteen-game draw. The final-point test edits the same score cell used by the UI and waits for the official file to be saved. It checks the partial and final CSV, the generated SOAP request, and the saved sheet after acceptance. The batch test checks UTF-8 bytes, preserves server errors and requires an explicit retry. The tests use synthetic credentials and responses. They do not establish that the live server accepts a particular file.

[SeasonReplayTests](PieterP.ScoreSheet.IntegrationTests/SeasonReplayTests.cs) also sends 547 of the 664 fully scored entries through MatchUploader to the offline connector. These four-player records include both lineups, captains and referee. The expected CSV fields come from the captured identifiers and signed scores. Start and end times are synthetic and the commissioner is left blank. Each of the five club cases checks its fixture count.

## Working with fixtures

[Season 27](../../fixtures/TabT/27) is linked into the integration project and copied to its build output. Fixture discovery uses the test output directory, independent of the working directory. Keep the archived input read-only. Player initials still accompany identifiers. Do not include raw fixture content in failure reports or external artifacts.

The five captures contain 2,061 club entries. A fixture between two of the five clubs appears twice. The replay keeps both perspectives and uses club, array index and fixture ID to identify a case.

- 664 entries have point scores for every individual game. Each case reconstructs sets, checks the game and team totals, compares CSV set encodings and reloads a saved match. A negative zero means the away player won 11–0. Administrative adjustments can change the published score, so the comparison uses the on-table totals in MatchDetails.
- 950 dated fixtures have no score, individual games, bye or team forfeit. Five club cases check calendar lookup, home filtering and opening an incomplete sheet.
- Other entries stay in the archive counts. The suite does not infer missing point scores. The reconstructed sheets test score data and do not recreate every lineup, captain or substitution.
- The roster checks read all 275 member files, then use category 37 for a member update per selected club. The XML reader uses generated TabT response types.

The connector integration tests use the generated WCF client with a custom in-process transport. RecordedTabT replaces the binding on TabTConnector's private `_fetcher` before the first request. The binding contains no HTTP transport. RecordedConnectorTests filters copies of season 27 responses in memory to replay one fixture and its clubs. ConnectorResponseTests supplies synthetic account, quota and upload responses. Neither requires live credentials or consumes API quota.

The small [partial match](Fixtures/Matches/Partial.ssjs) and its [expected CSV](Fixtures/ExpectedResults/Partial.csv) are synthetic. Store additional reviewed examples in these folders and reference them through FixtureRepository. Never update expected output automatically after a failure.

## Adding a test

```csharp
using var env = new TestEnvironment();
env.Clock.Advance(TimeSpan.FromDays(1));
var vm = new MatchBuilder().WithWins(9, 7).Open();
Assert.AreEqual(Winner.Home, vm.Score.Result.Value);
```

Each environment creates an independent service scope and a unique directory under the user's temporary folder. The database root is verified before accessing settings. Only the initial TestClub profile is seeded with season 27. Use `new TestEnvironment(seedSeason: false)` to start without a season. Reopen the same profile through `env.OpenProfile("TestClub")` to check a fresh read from disk. OpenProfile never supplies a missing season. Always dispose the environment within the test that created it.

Arrange scores through MatchBuilder before opening a view model. Editing a live match schedules a real delayed save. Await completion before disposal, as shown in WorkflowTests. Advancing TestClock changes application time only. Unsupported offline connector calls throw immediately. Implement a deterministic response for a new workflow rather than registering the production connector.
