# Gidubba backlog

The maintained list of outstanding work, deferred decisions and open questions. Shipped work is in `CHANGELOG.md` and
`docs/release-notes/`. Nothing here is authorized for implementation; the product owner (PO) sets each release's scope.
The Unique Results FGU extension is a separate project with its own `BACKLOG.md`; it is cross-referenced here, not repeated.

## Baseline (2026-12-09)

- **Public:** Gidubba 1.6.0, tag `v1.6.0` (`6c899b7`), released 2026-11-15.
- **1.7.0 packages accepted, publication pending (2026-12-09).** The exact package source is
  `248d669ddd4cfb63b666a3d5b011eabd0b3eb0da`. The full Release gate passed 2,751 tests. The owner passed fresh
  installation, upgrade from 1.6.0 including preservation of used Unique results, and portable ZIP launch and
  persistence. Later acceptance and backlog commits are documentation only. Public tagging and publication require
  separate owner approval. See `CHANGELOG.md` and `docs/fgu-export-beta.md`.
  The installer, portable ZIP and checksum manifest are preserved in `P:\RPG Frequencies\Gidubba\Releases\1.7.0`.
- **Editing workspace acceptance:** The owner verified live dddice rolling on return to gameplay and source comparison
  during import review. All 293 focused regression tests passed. Independent engineering review found no blocker.
- **Sidebar acceptance:** The owner passed visual and functional acceptance. All five review findings were resolved,
  independent follow-up found no material defects, and all 79 focused tests passed before acceptance. An unsubmitted
  collection name can remain after first-run import. The owner accepted that behavior as-is.
- **Unsaved-work acceptance:** All five owner scenarios passed, followed by acceptance of the final refinements and
  independent engineering review. All 79 focused tests passed for the final build.
- **Gameplay layout Phase 1:** Owner checks covered rolling, linked-table navigation, auto-follow, loop protection,
  the pinned controls and live dddice. Independent review found no blocking defects. The layout prioritizes the
  current outcome over Complete Result and Recent rolls after reserving space for the pinned controls. The owner
  accepted the tab order and the visibility of active options and warnings. Layout below the tested 1000×640 minimum
  can be constrained.
- **Unified Complete Result Phase 3:** All eight owner scenarios and both visual refinements passed; independent
  review returned PASS WITH QUALIFICATIONS with no blocking defects. The interactive trail is now the one Complete
  Result display, under a pinned header; the separate panel and its duplication of the current outcome are gone.
- **Current-outcome gameplay Phase 2:** All six owner scenarios passed and independent review found no blocking
  defects. Each step displays its latest accepted action and Recent rolls retains 50 entries. The owner accepted
  shared-path coverage for partial batches and exhausted Unique rows at a Back step. Latest roll overlay mode
  continues to show only the last result of a batch.

## Multi-column import (accepted, unreleased)

- All eight product acceptance scenarios passed, including imports from PDF-XChange Editor. The revised preview wording
  passed visual acceptance. The README covers the accepted workflow and the export chooser.
- **Public guide pending:** the updated HTML is at `C:/Users/adodg/Downloads/gidubba-guide-updated.html`. Website source
  consolidation is separate work. Reconcile the file with the maintained website source once confirmed and publish the
  guide alongside the app release after approval.
- **Post-1.7.0 consideration: user-assisted column separation.** When automatic detection cannot separate an imported
  table, let the user separate its result columns during Review instead of rebuilding it manually. The motivating
  example is a d66 Backgrounds table with one roll column and three result columns covering Background, Attribute,
  Skill and Equipment, without explicit column headings. Inspect the original clipboard formats and surviving column
  information before proposing a design. Favor explicit user control and reuse the existing multi-column import and
  aligned result-set workflow. No implementation is authorized.

## Known defects (pre-existing since 1.4.0; PO-recorded 2026-11-10)

1. **Resolved, unreleased: Review/Edit cleanup controls clipped.** Phase 4A groups cleanup commands in a menu and
   verifies that the toolbar is reachable at 1000×640.
2. **Resolved, unreleased: Edit → Cancel navigation.** Cancel returns to the edited table even if a folder or search
   hides it or the sidebar highlights a different table.

## Deferred defect

- **Collection list after saving across collections.** Saving a draft that belongs to collection A while collection B
  is selected saves the table to A. The sidebar can temporarily list A's tables while the collection and folder
  selectors still reflect B. Correction is deferred.

## Test infrastructure

3. **`RichTextPerformanceTests` is load-sensitive.** It still has absolute limits (ms per formatted row, keystroke < 250 ms)
   calibrated on an idle machine, and fails under normal desktop load (also on v1.5.0). Make it load-tolerant: ratios,
   retries, or an opt-in performance category outside the release gate.

## For consideration in 1.7 (PO decision 2026-11-15; no code authorized)

4. **Contextual linked-result presentation** in the Complete Result. Example: 2D6 Dungeon L1SR 11 "…roll on GOT1" → GOT1
   "Intuneric the Murk". Evaluate these together; one presentation may not fit every table:
   - (A) annotation in place ("roll on GOT1 → Intuneric the Murk"), never removing author text. About 145 of 153 2D6
     entries can be located.
   - (C) explicit author placeholders (e.g. `{GOT1}`), which the PO reconfirmed at 1.6 acceptance. This affects the trail,
     the exports, PUM and the overlay; a per-entry option would need a schema change.
   - **Rejected:** automatic prose substitution by grammar matching. Of 342 real linked entries, only 127 match strictly;
     of those, 72 read well, 44 become fragments, 10 run on and 1 is broken.
   - **Fallback** stays 1.6's separate parts: multi-table instructions, modifiers ("L1W -1"), conditional wording,
     multi-result-set targets, several rolls and deep chains.
   - **Copy rule:** Copy Complete Result copies exactly the assembled text the panel shows (no display-only captions or
     pending notes). Display and Copy must use the same assembled content.
   - **Named result-set labels** ("Room:", "Encounter:") stay as in 1.6 and could be revisited with 1.7.
5. **Deferred by the PO (1.6+), not implemented:**
   - Edit/Cancel resetting the trail;
   - link markers in the Roll listing;
   - standalone dice-line parsing outside a structurally matched multi-column header.

## Gameplay and editing follow-ups (PO review, 2026-12-09)

These are items to revisit. The Phase 2 checkpoint authorizes no further implementation here.

- **Current outcome and history.** Review current-result prominence and scrolling, including the minor initial-roll
  imperfection, and improve Recent rolls navigation and readability.
  - **Recent rolls review (Phase 3 acceptance observations, 2026-12-09).** Clicking a historical roll reopens its source
    table and discards the current gameplay sequence; the owner found this somewhat unintuitive. Expanded Recent rolls
    can take substantial vertical space from current gameplay. Not to be addressed before the planned Recent rolls
    review.
- **Result presentation.** Review compact result-set labels and results, typography and spacing. Revisit Complete
  Result sizing (the fixed room kept for results against Recent rolls and the dddice display) and transient movement
  during rolling. The contextual presentation decisions in item 4 still apply.
  - **Resolved (Phase 3, 2026-12-09):** Complete Result display duplication with the current outcome. The results
    appear once, in the unified Complete Result.
- **Streaming Overlay.** Revisit presentation of multi-roll results.
- **Gameplay and editing controls.** Review an Edit action beside the current table heading and revisit consistent visual styling.
- **Resolved, unreleased (Phase 4A).** Simplified the Review/Edit toolbar and Table Options, and enabled pasting rows
  into aligned result sets. Broader screen-reader popup-state improvements remain deferred.
- **Phase 4B deferred by product decision.** The existing aligned result-cell controls are accepted for this release.
- **Deferred product reviews.** Selective result-set rolling and blank-table creation each need a separate product
  decision before implementation.

## FGU export (standard public scope approved for 1.7.0)

- **Accepted:**
  - d36 default: live-accepted 20/20 on 2026-11-19, with Unique Results 0.9.2, in a disposable ArgosaSolo campaign.
  - Opt-in visible d66: live-accepted separately on 2026-11-20, with Unique Results 0.10.0.
- **Historical disposition (PO, 2026-12-05):** private, unreleased development. The 1.7.0 scope decision below supersedes
  that distribution decision. Exporter expansion remains deferred.
- **Where things are documented:** behaviour, identity scheme and known limitations are in `docs/fgu-export-beta.md`. The
  contract is in the Unique Results project.

6. **Release scope approved for 1.7.0.** Standard export ships with probability-equivalent d36 as default. Optional
   visible d66 stays in beta and requires acknowledgment before export. Unique Results stays separate and is
   distributed exclusively through the existing beta Discord community. The earlier live acceptance remains applicable.
   Owner acceptance passed all three release-safeguard checks: standard export has no acknowledgment, visible d66
   requires acknowledgment even when saving from the keyboard, and reopening with visible d66 remembered requires
   a fresh acknowledgment. All 81 focused FGU Release tests passed.
7. **B1: identity across `.tfcollection` releases** (PO, 2026-11-19).
   - **Goal:** FGU used state survives a collection being released as `.tfcollection` and imported again.
   - **Today:** import gives every row a new key (`newRowKeys: true`; test `An_imported_table_gets_new_keys…`), and the file
     carries no ids or keys (`Used_results_never_reach_the_file…`). Table ids in the file are positional (`t1`, `t2`…).
   - **The 1.4.0 rationale still holds:**
     - an imported table is a new table with no used results;
     - files carry content only;
     - within a library, a key names exactly one row.
   - **To investigate before any change:**
     - duplicate imports of one release;
     - copied tables;
     - import into a new collection or over an older one;
     - edits after import;
     - a v4 format with optional identity fields (older versions must refuse it or ignore it safely);
     - the exporter's record ids;
     - the tests that would change (portable round-trip tests).
   - The extension's side is its limitation D13, which is accepted for v1.
8. **B2: stable FGU record ids.** Done for library-backed exports (`id-` + table database id). Still open: the identity a
   table gets when it has none, which belongs with B1.
9. **Module metadata and credits.** The module installed for Tales of Argosa (`ea03a597…`) is this exporter's visible-d66
   output (`b5608699…`) with identical tables, ids and keys. It was then repackaged outside Gidubba:
   - display name "Gidubba Tables for ArgosaSolo (compatible with Tales of Argosa)";
   - author "Gwydion (community adaptation, CC BY-SA 4.0)";
   - a locked Credits & Licensing record (`reference.encounters.credits_licensing`) with a library link;
   - a zip without compression.

   A plain re-export loses these. This is a future product decision (PO, 2026-12-05): either the exporter offers a display
   name, author and credits record, or the repackaging stays a documented downstream step. Module name and record ids must
   not change (Argosa links to `reference.tables.id-…@Tales of Argosa - Gidubba Tables`).
10. **Personal tables in FGU: editability and Unique Results configuration visibility** (Argosa backlog). The exporter writes
    read-only module data (`<reference static="true">`), so exported tables can't be edited in FGU. Whether exported or
    personal tables should be editable, and how their Unique settings should be seen, is an open question shared with the
    Unique Results project.
11. **Basic Card Tables card-deck export: deferred decision** (Unique Results PROPOSAL D11; integration spec M16 and F2).
    - **What exists:** only the P2 prototype, a probe generator and validator in `C:\Gidubba-FGU-Investigation\P2`. No
      card-deck export option has ever shipped in Gidubba, so the "existing option" M16 refers to exists only there.
    - **Rule if it were built:** only tables where every row is Unique, equally weighted and with identical boundaries are
      eligible. It needs Basic Card Tables, an editable path and no dice node; never bundle that extension.
    - **Decision:** D11 (drop the card-deck approach in favour of the Unique Results fields) is deferred until the
      integration has passed its FGU acceptance; M16/F2 (keep or retire it as a choice) is the PO's call at that point.
12. **Accepted live (2026-12-08): d36 → visible d66 → d36 in the same campaign.** FGU 5.1.18, `ArgosaSolo_Test`, and
    Unique Results 0.10.0 in permanent TEST. With the synthetic **Omens d66** fixtures, the first used key survived the
    switch to visible d66, 11 was refused, and 51 consumed the second Unique result. Back on d36, both keys persisted,
    totals 1 and 25 were refused, and repeatable total 7 worked with the count still 2 of 2. Both persisted keys were
    verified against the d36 fixture after closing FGU. The known clipped Unique heading remains cosmetic (UR-1).
    The disposable campaign is retained outside active TEST at
    `C:/Projects/Argosa-FGU/argosa-fgu-starter/local-evidence/2026-12-08-omens-d66-migration/`.

## Historical requests: status, checked against source on 2026-12-05

| Request | Status |
|---|---|
| Contextual linked and inline dice results | Complete Result shipped in 1.6.0; contextual presentation is item 4 |
| OBS Complete Result | Shipped in 1.6.0 ("Overlay shows: Complete result"; Latest roll stays the default) |
| Temporary situational modifiers | Shipped (rc11; entry fix rc26): README "Situational modifier" |
| Bulk joining of selected text | Shipped in rc10: Paste Table "Join Lines"/Ctrl+J joins a selection. Review joins one row into the row above |
| Multi-roll convenience | Shipped in rc15: README "Several rolls at once" |
| Optional modified-result clamping | Shipped: "Clamp to table range", per table |
| Questline clipboard export | Copy Table Text (Spaces) shipped in rc22 (PR #1). **Open:** Questline import was never verified, and there is no Questline-specific format |
| Matrix / two-axis rollable tables | **Deferred (PO, 2026-12-05), undefined:** no spec, investigation or code found. Needs a PO definition before any assessment |
| Personal table editability, Unique Results configuration visibility | Item 10 |

## Deferred investigations (PO, 2026-12-05: deferred; no work authorized)

- **macOS.** M1 was paused on 2026-10-15, waiting on tester feedback.
  - Findings:
    - E2 PDF clipboard: fails across readers;
    - E3 Avalonia rich text: CONDITIONAL PASS;
    - E4 Avalonia embedded dddice: CONDITIONAL PASS;
    - E1 dddice in WebKit: report in its folder.
  - Evidence (the local folders were removed on 2026-12-05; their source, reports and results are archived without build
    caches):
    - pCloud `Investigations\Cross-platform-experiments.zip`: the architecture review (decision brief; no decision made)
      and E1–E4;
    - pCloud `Investigations\macOS-M1-validation.zip` (start with `M1-RESUME-CHECKPOINT.md`);
    - GitHub `Gwydione/tableforge-m1-mac-check` (`e0e5c25`);
    - tester packages in OneDrive `Documents\TableForge\send-to-testers`.
- **Linux.** An unofficial port, origin unknown, is in `Downloads\Gidubba-gidduba-linux.zip` (also on pCloud). Its HTTP 402
  room-limit report led to the 1.5.1 dddice room fix. No decision yet.
- **Image import** (`C:\Projects\TableForge.ImageSpike\REPORT.md`; Python environments removed, the full spike is in pCloud
  `Investigations\ImageSpike.zip`). Question: is a table image cheaper to correct than to retype? Mean over 12 upright images,
  structure/text scores:
  - PP-StructureV3 (GPU): 0.716 / 0.979;
  - Tesseract: 0.688 / 0.926;
  - Azure: written but not run.
- **PUM Companion.**
  - Export shipped in 1.1.0, nested `{{…}}` rolls in 1.3.0; the investigation is closed (`C:\TableForge-PUM-Investigation`).
  - Residual: the one-time OBAC bundle (39 tables) was never approved or generated.
  - The Yes/No Oracle is on hold: the rulebook says d6, but the collection's table #165 has a d4 mis-entry, not corrected.

## Records and protected material

- **Release procedure:** README "Producing the release", `docs/RELEASE_TESTING.md`, `publish.ps1`.
  - `publish.ps1` deletes `publish\release` on every run, so `publish\` is never an archive.
  - Accepted packages live on the GitHub release, in `C:\Gidubba-<version>-Release` (current release only) and in pCloud
    `Releases\` (stable 1.0.0–1.6.0; pre-release RCs are on GitHub only).
- **Routine data backup:** README "Your data and backups". Copy to OneDrive `Documents\TableForge Backup\<date>`.
- **Recovery locations:**
  - OneDrive `Documents\TableForge Backup\Gidubba-Recovery-2026-12-05`: the pre-reconciliation checkpoint, kept unchanged.
  - OneDrive `Documents\TableForge Backup\Gidubba-Final-2026-12-05`: the final reconciled git bundles and the 1.4
    acceptance test data.
  - pCloud `P:\RPG Frequencies\Gidubba`, the long-term copy:
    - `Source\`: final bundles and the pre-history-rewrite repository;
    - `Releases\`;
    - `Private-beta\`: the accepted FGU beta build, the visible-d66 worktree build, fixtures and the rollback pair;
    - `Recovery\`: app data without WebView2 or the dddice login, personal collections, and the 1.4 acceptance test
      data (pristine 1.3 database and owner test data, kept apart from production);
    - `Investigations\`.
- **Accepted FGU beta artifacts (not in git):**
  - `C:\Gidubba-FGU-Investigation\P3-beta\ACCEPTED-2026-11-19` (d36 build and module, with Unique Results 0.9.2);
  - visible-d66 fixtures and RC: `C:\Projects\visible-d66-fixtures`;
  - rollback pair (d36 module `176281ba…` plus Unique Results 0.9.2 `47ce6366…`): `C:\Projects\fgu-backups`.
  - The investigation's own `BACKLOG.md` is superseded by this file.
- **Compatibility that must not change:**
  - `TableForge.exe` and its install folder;
  - the data folder and `TABLEFORGE_DATA_DIR`;
  - the installer `AppId`;
  - `.tfcollection` v1–v3 and schema 12;
  - the FGU identity scheme;
  - the module name *Tales of Argosa - Gidubba Tables*.
- **Dropped 2026-12-05:** the diagnostic dddice RollTiming stash (never to ship). It can be recovered as `refs/stash` from
  the Gidubba bundles.
