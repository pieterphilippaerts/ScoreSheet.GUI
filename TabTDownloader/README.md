# TabT fixture downloader

This standalone Windows Forms project uses the repository's generated `TabTService.TabTAPI_PortTypeClient` and its VTTL endpoint. It needs .NET Framework 4.8 and the repository checkout. From the repository root, build with `dotnet build TabTDownloader/TabTDownloader.csproj`. Start `TabTDownloader/bin/Debug/net48/TabTDownloader.exe` when you are ready to use the account.

## Collect a season

1. Enter your VTTL credentials. Leave Diest blank to resolve it by name in GetClubs. If there are multiple matches, supply the exact UniqueIndex from that file. `SH08/002` looks like a fixture code and is not sent as a club ID.
2. Choose the maximum number of calls for this run. The default is 25. Opponent rosters are optional and can add many calls. The five selected clubs' own rosters are included automatically.
3. Click **Log in and resume**. This sends one Test request. Review the server's reported quota before approving any more calls. The cap counts calls, not TabT quota units. There is no automatic retry or scheduled restart.
4. Watch the log for the season, resolved club names, fixture counts, results and missing data. Stop waits for the current call to finish. A subsequent run logs in and checks the current season again, then reuses completed XML files for that season. Use the same account and options to finish a snapshot.

A fresh collection takes 16 calls before member lists. Two calls cover login and season discovery, four fetch shared reference data and ten fetch teams and detailed fixtures for five clubs. The remaining calls fetch one roster per distinct club and division category. Requests are sequential with a one-second pause. A SOAP fault or network failure stops collection.

## File layout for future tests

Paths are relative to the repository root. Discover season directories under `fixtures/TabT` and select a specific season ID for repeatable tests. No ScoreSheet profile is involved.

```text
fixtures/TabT/<season-id>/
  GetSeasons.xml
  GetClubs.xml
  GetPlayerCategories.xml
  GetMatchSystems.xml
  GetDivisions.xml
  <club-UniqueIndex>/
    GetClubTeams.xml
    GetMatches.xml
    GetMembers-<category>.xml
```

The five primary clubs are Sokah (A176), Diest (resolved at runtime), Logis (BBW165), Hasselt United (LK084) and Rooigem (OVL088). Opponent-only folders contain member files. The archive keeps both copies when two selected clubs play each other. Use MatchUniqueId or a season and MatchId pair when counting distinct matches.

Each XML file is the original incoming SOAP entity body at the WCF encoder, before deserialization. HTTP headers, requests, login replies and credentials are excluded. [GetMatches](https://api.frenoy.net/classGetMatchesRequest.html) uses the current season, club and WithDetails=true without date filters. Missing scores and absent detail blocks stay as returned. Member requests use the same category selection as ScoreSheet without extended personal information.

For offline replay see `Download.Read<T>`. Pass the generated payload type, for example `GetMatchesResponse`, rather than the WCF message wrapper `GetMatchesResponse1`. The reader skips the SOAP envelope and deserializes the body using the TabT namespace. This can be reused in test infrastructure without creating a client.

Only completed downloads have an XML extension. A .part file is overwritten on the next attempt. Cached XML is never refreshed automatically. To deliberately take a fresh snapshot, move the existing season directory aside first. Runs on different dates can otherwise combine responses captured at different times.

**Keep raw fixtures private.** Responses can contain identifiable player and club data. The download tree is ignored by Git. Review and anonymize a separate copy before sharing or committing any fixtures.
