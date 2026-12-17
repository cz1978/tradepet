# Changelog

English | [简体中文](CHANGELOG.md)

## 1.3.0 — 2026-12-17

- **Watch gold even when flat.** TradePet reads XAUUSD or GOLD quotes from the local MT5 or MT4 terminal, including common broker suffixes. No additional data key is needed. Stale quotes or insufficient history show “Waiting”.
- **Intrabar alerts.** TradePet checks for breaks of the previous 20 completed M5 highs or lows and for a Bollinger Band squeeze release from the Keltner Channel. Each direction and release can trigger once per candle. Risk alerts take priority.
- **Five states and 15 animations.** Each state rotates through three actions. Hover over XAU for the symbol, quote, channel, ATR and momentum.
- **Upgrade.** MT4 users must update and reattach the read-only bridge. MT5 users upgrading from 1.2.0 can keep their existing bridge.

## 1.2.0 — 2026-12-14

- **Daily briefing** shows a bubble after the first successful connection of each trading server day. Right-click the pet to see today’s plan, active goals, upcoming high-impact events and behavior warnings from the previous seven server days. Automatic briefings can be disabled in settings.
- **Carry forward the last action.** The briefing and daily report use the most recent completed review for the same account, skipping drafts and gaps. Select the previous action from the daily review suggestions to reuse it. Existing text stays in place until you choose a suggestion.
- **Profit giveback monitoring** shows realized, floating and total P/L, the daily peak and the amount and percentage given back. Set a starting profit and up to three percentage thresholds per account. A jump triggers only the highest level crossed. Each level fires at most once per server day.
- **Alert center** lists deliveries and notices for the current account and server day. See which alerts were acknowledged, snoozed or muted, or filter for risk alerts with no recorded action.

## 1.1.1 — 2026-10-25

- Floating-loss alerts support **Mute this episode**. Acknowledgement, snooze and mute clear obsolete queued reminders; later loss episodes are handled separately.
- Pet movement alternates left and right. Opening, holding, closing, disconnection and daily-target reactions follow the current position state without interrupting active risk alerts.
- Skip unchanged position/day writes, checkpoint market-driven snapshots every five seconds and batch each P/L sampling cycle in one transaction. P/L sampling remains approximately once per second.
- Cache unchanged open-position history for up to 30 seconds while retaining incremental execution polling; invalidate the cache on position/session changes and retry empty results promptly.
- MT5 Bridge **1.2.1** coalesces host-chart edits and uses a five-second minimum fallback scan. Logs identify the running bridge version; the pet movement timer stops while idle, hidden or locked.

When upgrading an existing MT5 connection, exit TradePet, extract the complete package and restart TradePet. After the updated bridge is installed, remove and reattach **only TradePetBridge on its existing chart**, preserving its input settings (especially loss-zone visibility). Copying the EX5 file alone does not confirm that the running EA has reloaded. Verify `MT5 Bridge running version: 1.2.1` in the TradePet log. Do not remove another EA or restart MT5 for this step.

Validation: 537 .NET tests excluding desktop UI tests and 30 Python tests passed, covering alert deduplication/muting, trading-state reactions, position-history caching and sample transactions.

## 1.1.0 — 2026-10-22

- Paste or import entry screenshots and review them with the trade. Reason prompts remain optional and default off.
- Independently disable tap responses, save/review feedback, ambient animations or sounds. Sounds default off; quiet mode suppresses playful interactions.
- Replay supports zoom, pan, crosshair/OHLC, M1/M5/M15/H1 linked charts and entry/exit/event navigation. MT4 requires the updated bridge; missing market data is never synthesized.
- View sampled net/realized P/L, observed peaks/troughs and giveback, with reliable excursion summaries by strategy and server entry hour. Sampling gaps stay explicit; final results remain hidden until close unless revealed.
- Local source updates display their build time in the console title and Settings, record the running assembly, and repair shortcut targets, working directories, icons and launch arguments on every update.

- Simplify companionship: click for a friendly wave, double-click for today's status, use Quick note for recording and Quiet company for fewer interruptions. Entry/exit forms and report popups default off while reports remain automatically archived. Migrate legacy defaults once, then retain explicit choices. Closed trades receive calm company regardless of profit or loss.
- Upgrade the native SQLite engine from 3.41.2 to 3.53.3, including the official WAL-reset corruption fix; verify the engine version, concurrent writes/checkpoints, backup contents and restart integrity.
- Priority-ordered reminders, per-position stop-alert delivery, and snoozed alerts revalidated against the account, positions and current risk.
- Complete trade plans can be entered or composed from one entry, stop-reference and target-reference chart object for the same symbol. Saved prices are frozen. Entry-range matching is separate from evidence-based stop, target and exit checks.
- Graphical replay displays actual candles, quotes, executions and stop/target levels on a synchronized timeline without filling gaps or exposing future prices.
- Open Offline account archive from the pet menu or review page to query, edit and replay cached data by account and date without starting or switching terminals.
- Overview displays account-currency stop-risk lower bounds, estimated drawdown to stops, margin fields and data completeness. Missing stops/valuations are unknown. MT4 margin fields require reattaching the updated bridge.
- Goal notification switches control goal reminders. Automatic targets assess observed-opportunity adherence (0–100%); unknown samples are not passes, and end conditions require manual review.
- Automatic daily migration backups are validated and retain the latest seven copies; disable in Settings. Packages include the database, attachments, reports and managed MT4 raw order/tick archives, with existing hash/path/integrity checks and rollback on restore.

Validation: 499 .NET tests excluding UI automation and 28 Python tests passed, covering replay isolation, interval selection, sampling semantics, companion preferences, storage and backups.

## 1.0.0 — 2026-10-18

- Publish stable version 1.0.0 with all performance improvements, reliability fixes and daily-report date navigation from the previous release. Trading, calculation and storage logic are unchanged in this release.
- Align the application, downloads, bilingual documentation and GitHub release on the stable version, without the prerelease label.
- Default the publishing workflow to stable releases. Candidate versions require an explicit user request, preventing future updates from automatically adding candidate labels.
- Retain the previous validation of 408 relevant .NET tests and 25 Python tests. Additional checks cover update-version comparison, the publishing script, package version/source correspondence, download checksums and local shortcuts.

## 1.0.0-rc.12 — 2026-10-18

- Optimize behavior analytics with chronological scans and sliding windows, using the most recent 20 trading days consistently. Cache daily deals, trades and behavior results with invalidation for account, date, offset, history and record changes.
- Correct daily high-water P/L for positions partially closed across days, preventing false giveback alerts. Fix a deadlock between nested runtime tasks and maintenance operations.
- Resend required deals during history retries and continue retrying a failed final month, avoiding missed records after persistence failures or premature completion.
- Run review and daily-report calculations in the background and reuse aggregate results across pages. Daily reports support previous/next day, today and date selection, retain unsaved summaries by date, and reject stale account results.
- Reuse position rows and notify only changed fields. Reuse commands for batch ingestion, skip identical deal/trade/cash-flow updates and batch trade reprojection into one transaction.
- Repair and verify desktop, Start Menu and existing taskbar shortcuts on every local update. The complete Windows x64 package includes .NET 8, isolated Python, MetaTrader5/NumPy, read-only MT4/MT5 bridges and bilingual documentation. Database schema remains 11.

Validation: 408 relevant .NET tests and 25 Python tests passed, covering concurrency, cache invalidation, cross-day P/L, history retries, repeated ingestion and review pagination; no window automation was run. Synthetic benchmarks reduced behavior analytics for 100,000 historical trades from about 32.9 ms to 3.65 ms and pagination over 5,000 review trades from 33–36 ms to 0.05–0.17 ms. Actual timings depend on data and hardware.

## 1.0.0-rc.11 — 2026-10-09

- Entry-reason and exit quick-review cards add Skip all. It clears the current account’s queue for that card type, without saving a review or marking it completed. New trades can still prompt.
- Daily reports add Fill daily summary: after trading ends, confirm the generated facts and select or write one next action, then save. Daily-summary status is separate from optional individual trade reviews; unfilled trade records no longer become mandatory catch-up tasks.
- Failed daily-summary saves retain input. Successful saves refresh the report and workspace, with draft, completed and reassessment states while preserving existing pre-session and intraday notes.
- Exit execution and emotional state are stored separately from entry and legacy whole-trade reports, with a No preset exit rules choice. Missing reports are not inferred. Trade archives, daily reports, behavior summaries and exports show the corresponding reports while retaining legacy text and revisions.
- The complete Windows x64 package retains .NET 8, isolated Python, MetaTrader5/NumPy, read-only MT4/MT5 bridges and bilingual documentation. Database schema remains 11.

Validation: 417 .NET tests and 26 Python tests passed, covering daily summaries, popup skipping, exit reports, legacy-record compatibility and backup recovery. Portable-package verification results appear in this version’s release notes.

## 1.0.0-rc.10 — 2026-10-05

- Pet popups now capture execution, emotional state, skipped opportunities and trading summaries alongside quick entry reasons/reviews.
- Seven automatically observed seven-day goals cover cooldown, size increases after a loss, dense entries, rushing back after a loss, loss-zone reentry, repeated price-area entries and price concentration. Recent reminders determine ordering; details collapse so choices remain visible. Disabled rules, missing evidence and inapplicable entries do not become passes.
- Saving a quick review completes it; subsequent summary edits retain completion. Reports, calendar and workspace share completion semantics, explicit account/date scope and deduplicated trade P/L associations.
- Exit-reason choices show the same selection highlight as execution/emotion choices. Inferred reasons, manual corrections and reopening saved reviews remain synchronized while preserving inference labels and handwritten text.
- Eight top-level pet menu entries retain direct access to common popups; review tools and display/settings are grouped. Tray menus match.
- SL/TP and volume changes retain sampled timing; unsampled edit times and unreconstructed opening-day positions are not invented.
- Local updates deploy to the existing shortcut installation. GitHub publishing verifies the source commit, tag, package version and assets.
- The complete Windows x64 ZIP and SHA256 checksum retain .NET 8, isolated Python, MetaTrader5/NumPy, MT4/MT5 read-only bridges and bilingual docs. Schema 11 and protocols remain compatible.

Validation: 411 .NET tests and 23 Python tests passed, covering review accounting, goal applicability, localization, WPF pet interaction and backup recovery. Portable-package verification results appear in this version's GitHub release notes.

## 1.0.0-rc.9 — 2026-10-04

- Simplified Chinese / English UI preference, saved across restart. Pages, pet cards, tray menus, dynamic messages, field descriptions and new reports use the selected language. Raw trade data, handwritten reviews and existing reports retain their original content.
- Chinese/English counterparts for all repository Markdown documentation; portable package includes bilingual overview, installation and changelog.
- Saving a quick review immediately counts towards completion without a second confirmation in the full form. Reopening retains saved content; revision conflicts do not overwrite newer records.
- Repairs older quick reviews saved as drafts, using the old saver's explicit format and retaining content/timestamps. Ordinary manual drafts remain unchanged.
- After-loss entries use the actual losing streak before each entry and reset on a win or breakeven. Below a valid threshold, the count is zero; reaching it once no longer includes all later entries that day.
- Save/query refreshes current-date facts/completion. Failed history reads clear stale statistics/export previews, retain unsaved edits and show failure.
- Overview rebuilt with trade drill-down from return, drawdown and account-equity curves; monthly performance, distributions and multidimensional attribution. Missing samples/risk stay unknown with explicit accounting.
- Aligns daily bars with date ticks, shows the date for a single day and avoids duplicate ticks over short ranges.
- Navigable monthly P/L calendar with server-date trades/journals.
- Classification analysis, structured strategy rules/validation and opportunity links to saved strategy versions.
- Field descriptions, empty states and interactions; `TradePet.exe --review` opens reviews directly.
- Updates Windows x64 portable package and stable local launch directory; retains schema 11 and existing protocols.

Validation: 397 .NET and 23 Python collector tests passed, covering quick-review save/reload, legacy repair, completion refresh, streak reset, failure recovery, chart drill-down, distributions, calendar, rule validation, strategy links, language preference persistence and Chinese/English rendering. Seven console pages' button bindings and placeholder integrity across 2,486 English resources were checked.

## 1.0.0-rc.8 — 2026-10-04

- Quick review becomes a pet-side card rather than a centered/focus-stealing window. Saving goes directly to Trade archive → Saved reviews, reading all saved records for the account. Long reviews/evidence are optional; failed saves retain input and allow retry.
- Actual entry-reason capture: select, write or skip after a new entry, stored by account/position and shown in archive/period exports. Entry and review prompts default on with independently persisted switches; backfilled history does not prompt.
- GitHub release checks on launch/every six hours, manual check/open page, one notification per new version, no automatic installation or trading-data transmission.
- Daily profit goal accepts amount/percentage against the day's baseline balance. Consistent intraday risk inputs; removes mandatory handwritten structured plans/strategy/setup fields from the main UI while retaining chart-object capture/existing data.
- Daily reports add actual M5 context/coverage. Unlinked plans are not violations; missing strategy/setup does not generate classifications. Insufficient process evidence stays unknown; P/L does not establish psychological entry/exit reasons.
- Period MD exports all queried filtered results with dates/count, removing the current-page selection choice. Daily/full MD retain local accounts; public ZIP hides account/server/path, with manual screenshot redaction.
- Bundles .NET 8, Python/dependencies, MT4/MT5 bridges, installation/changelog and SHA256. Schema 11/protocol unchanged.

Validation: 377 .NET tests for switches/reload, version comparison/failures, pet cards/focus, retry, account-isolated entry reasons, full-filter export, market context and percentage goals. Settings/card layouts and a local read-only bridge connection checked. No real order, close or modification was performed; simulated tests are not live execution acceptance.

## 1.0.0-rc.7 — 2026-10-01

- Seven-step console and four-step review guides: automatic first display, skip, persisted completion and manual revisit. Units/requirements in hover hints.
- Separate daily-plan persistence with positive/integer validation; same-direction limit means same symbol/direction total, loss-zone radius uses price ticks.
- Structured plan checks symbol, zone, reference entry, stop/target; failures do not report success. Chart imports require connected account/current bridge chart; account switching clears old links.
- New queries reset page while explicit paging remains; invalid custom dates and all-tab save/conflict failures are explicit.
- Manual historical database repair outputs a new copy only, archives duplicate versions, verifies integrity/original records, never automatically replaces user data.
- Complete Windows x64 ZIP/SHA256 with .NET 8, Python, collectors, bridges and docs; database/protocol unchanged.

Validation: 154 relevant .NET tests, guide layout/navigation and three historical-repair tests passed. Local MT5 read-only connection/continuous samples checked; user confirmed pet visibility. More terminal/execution scenarios remain needed; automated samples are not real execution acceptance.

## 1.0.0-rc.6 — 2026-09-29

- Bundles official Python 3.13.15, MetaTrader5 5.0.6147 and NumPy 2.4.3; first MT5 setup needs no Python installation/dependency download.
- Prioritizes the bundle over old user environments. Wizard identifies bundled status and asks for complete extraction if damaged.
- Build verifies Python download/dependency/collector imports; embedded collectors use explicit UTF-8 and unbuffered output.

Validation: three runtime-path and 23 Python tests. ZIP reextracted into a Chinese/space-containing path; system Python excluded and pip downloads disabled. Bundled imports, both collector entry points and Windows PowerShell 5 environment checks passed. Damage reports failure without installing user dependencies. Database/trading logic unchanged.

## 1.0.0-rc.5 — 2026-09-28

- Account-isolated persistent MT4 raw order archive, recheckable after scope reduction, restart or offset change.
- Validates partial closes using broker `from #` / `to #` tickets and attributes, groups original positions, restores initial total volume, preserves each close's P/L/fees/ticket and counts complete only after full closure. Snapshot/history position signatures avoid mistaking replacement tickets for new trades.
- Schema 11 regroups old independent-ticket projections, retains review documents/revisions, carries notes/attachments to grouped trades and marks rereview.
- Actual MT4 quote archive/replay: attached-symbol OnTick and one-second samples elsewhere; actual second timestamps/gaps, no invented milliseconds/full coverage.
- Forex/CFD initial risk uses contract size, P/L currency and conversion quotes; base-currency accounts convert at stop. Futures retain broker tick-value calculation; missing parameters stay unknown.
- M5 requests select symbols automatically and reject invalid symbols, exposing MT4/MT5 suffix differences. Report accounting/support/install docs updated.
- Stale snapshots no longer terminate MT4 collection; remain disconnected until valid data returns.

Validation: 351 .NET tests for partial-close chains/reductions, idempotence, reduced history, offsets, legacy note migration, quote isolation/limits, currency conversion and reconnect. MT4 compiled with zero errors/warnings. Read-only MT5 `order_calc_profit` verified EURUSD, XAUUSD and USDJPY stops in both directions: six cases agreed at account-currency precision; no trading calls.

Post-release hardware integration (2026-09-28): after reattachment, valid snapshot/history and position signatures persisted. Checked broker UTC+3, one actual position, 11 chart objects/plan mapping, 275 M5 bars and 1,162 quotes. Official replay wrote/read quotes through an isolated test database; ViewModel used broker time. Four position P/L samples saved. Without SL, initial risk stayed unknown; open trade excluded from complete counts; repeated sync was idempotent. No order, close or modification, production migration or full UI acceptance.

Remaining nonequivalence: unread MT4 history, pre-collection ticks, partial closes lacking broker links and historical DST cannot be reliably reconstructed. Calendar remains public weekly data. The real test account had no closed trades; real partial-close/closed-P&L/stop-risk reconciliation still lacked samples. Automated examples do not replace real execution validation.

## 1.0.0-rc.4 — 2026-09-28

Source, self-contained Windows x64 ZIP and SHA256 files were released together; README/install links pointed to `rc.4`.

### MT4 feature coverage

- Updated read-only bridge synchronizes terminal-loaded history, commission, swap and cash flows into statistics, behavior, loss zones, quick reviews and daily reports. Reconnect, repeated sync and order corrections are idempotent.
- Chart-plan import/recording and loss-zone chart display, scoped to selected terminal/account, without trading operations.
- M5 candles from the selected terminal through the shared review/replay flow; request/account/symbol/time validation.
- Position samples for MAE/MFE/giveback. Risk estimates use broker tick step/value, account currency, size and stop distance. Only reliable entry samples qualify for initial risk/R.
- Forex Factory weekly calendar and high-importance advance reminders, refreshed about every 15 minutes. Fetch failures explicit; requests contain no trading account/positions.
- Old plugin, uncalibrated time, failed/expired history explicit; dependent home metrics show “—”, not zero trades.

### Time and reports

- MT4/MT5 trading days and UI times consistently use broker server time, fixing mixed PC-local/UTC trade lists, timelines, quick reviews, behavior details and replay.
- Resizable report with Overview/actions, Trades/risk and Full Markdown tabs; scrollable trade table.
- Rechecks trades, behavior and equity by server day, excludes adjacent-day records and uses consistent overview/detail data.
- Cooldown violations count actual risk-triggering records only, excluding normal evaluations so violations cannot exceed risk alerts.

### MT5 differences and upgrade requirements

- MT4 needs All history selected; only terminal-loaded records are readable and full coverage cannot be confirmed. Uncollected process data is not invented.
- MT4 history uses order tickets; MT5 uses executions. At this release each closed MT4 ticket counted independently; partial-close remainder tickets were not guessed/grouped. Fees belong to closing day; ticket volume is not original maximum position size.
- MT4 cannot natively backfill historical ticks. M5 retains gaps/coverage. Public weekly calendar lacks live actuals and MT5-equivalent post-release notifications.
- MT4 raw times are server times; internal UTC uses current calibration. Historical DST cannot be recovered from order APIs, limiting UTC alignment/holding duration across DST. PC-local time does not define trade dates.
- Install/reattach the updated bridge after upgrading. During closed markets without a known offset, set `InpServerUtcOffsetMinutes` or wait for a quote. Do not clear the database.

Validation: 339 .NET tests for mapping, isolation, midnight boundaries, persistence/reports, idempotence, candle protocol and calendar; chart-plan create/change/delete/dedup also verified. Both bridges compiled with MetaEditor and self-contained Windows x64 output built.

Post-release integration (2026-09-28): updated EA on logged-in WeTrade MT4 demo verified UTC+3, cash records, empty-account reviews/reports and repeat-sync consistency. Eleven real chart objects entered plan processing; XAUUSD returned 275 M5 bars; weekly calendar returned 141 server-time events. Isolated local database, no orders/closes/modifications. No real closed trades were available; real closed P/L, partial-close and position-risk scenarios remained unverified. Not all UI flows were covered, and equivalence across brokers/MT5 was not claimed.

## 1.0.0-rc.3 — 2026-09-25

- Adopts standard [MIT License](LICENSE), `Copyright (c) 2026 cz1978`.
- Repository/package contain the license; README/install explain commercial use, modification and redistribution.
- Repository renamed to `cz1978/tradepet`; download/install/clone links updated.
- Licensing, docs, packaging and version only; functionality identical to `rc.2`.

## 1.0.0-rc.2 — 2026-09-25

Still a release candidate, focusing on reduced intraday interruptions, simpler setup and MT4 live monitoring.

### Quiet quick reviews

- Closes silently join a review queue instead of opening a centered topmost window.
- Pet/tray Quick review opens one trade at a time; repeated access returns to the existing window.
- No forced topmost/focus. Later requeues after ten minutes without reopening automatically.
- Generated exit/giveback/improvement clues with take-profit/stop-loss and manual profit/loss/breakeven presets and free editing.
- Analysis is an inference from retained evidence. Missing/stale/conflicting samples have explicit limits; an inferred reason is not terminal-confirmed execution.

### Initial setup and connection

- Four-step platform/terminal, connection preparation, status and pet-preferences wizard.
- Detect/repair MT5 dependencies or choose installed Python 3.13.
- Discovers running, registered and portable terminals. Missing saved terminals do not silently switch.
- Successful saving suppresses future automatic wizard display; Set up later remains incomplete. Restart after platform/terminal/environment changes.

### Read-only MT4 monitoring

- Local MQL4 plugin/file adapter for accounts, positions, pending orders and floating losses.
- No Python, DLL or trading permission; attach to one chart.
- Stale after ten seconds without update, removal or disconnect.
- At this release, history, full reviews, chart plans, calendar and reports were not connected; history-dependent metrics showed “—”.

### Installation/upgrades

- Self-contained Windows x64 ZIP with .NET 8, both plugins and Chinese instructions.
- Source release script accepts explicit compilers/output directory.
- Exit and back up `%LOCALAPPDATA%\TradePet` before extracting to a new directory. See [INSTALL.en.md](INSTALL.en.md).
- Queue is process-local; historical trades remain accessible after restart and saved reviews/notes persist in the database.

## 1.0.0-rc.1 — Initial public source

- MT5 read-only collection, desktop pet/mini positions, intraday alerts, chart plans and loss zones.
- Review workspace, macro calendar, daily reports, local attachments and backup/restore.
