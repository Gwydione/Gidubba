# Export to Fantasy Grounds Unity

Standard export is approved for Gidubba 1.7.0. Visible d66 remains an optional beta. Gidubba 1.6.0 has no FGU export.
**Live FGU acceptance passed 20/20 on 2026-11-19** for the default d36 export (FGU, ArgosaSolo ruleset, Unique Results
0.9.2; private record in `C:\Gidubba-FGU-Investigation\P3-beta\LIVE-CHECKLIST.md`). The opt-in visible d66 was live-accepted on
2026-11-20 with Unique Results 0.10.0. The exact accepted builds and modules are kept outside git (see `BACKLOG.md`, Records).

Contract: *Gidubba → Fantasy Grounds Unity: Unique Results integration specification* 1.0.1. The contract is unchanged since 1.0,
and the spec describes Unique Results 0.9.2, which supports non-repeating rows in the default export. Ordinary tables
need no extension. Unique Results is distributed separately and exclusively through its existing beta Discord community.
Visible d66 adds Unique Results'
`docs/visible-d66-contract.md` and needs 0.10 or later. Both documents are kept in the Unique Results repository.
Background: P1 `FINDINGS.md` (native export) and P2 `FINDINGS-P2.md` (Basic Card Tables). Open exporter work: `BACKLOG.md`.

## What it does

Collection screen → **Export to Fantasy Grounds Unity…** → review → **Save Module…** writes one `.mod` file:

* `definition.xml` (name, display name, category, author, one `<ruleset>` per configured ruleset) and `db.xml` at the root;
* every table of the Collection as read-only module data (`<reference static="true">` → `tables`), one `<category>` per folder,
  Unfiled tables directly under `tables`;
* CoreRPG table records: `name`, `description`, `dice`, `mod`, `resultscols`, `labelcolN`, `locked`, `notes`, `tablerows`;
* the Unique Results row fields on Unique rows only (`uniqueresult` = number 1, `uniqueresultkeys`), and
  `uniqueresultsversion` = 1 on tables with Unique rows. **No used state, ever.** No Basic Card Tables fields.

Code: `TableForge/Export/Fgu/` (engine), `TableForge/Export/FguExportSource.cs` (reads the library),
`ViewModels/FguExportReviewViewModel.cs`, `FguExportReviewWindow.xaml`.

## Identity scheme

| FGU identifier | Comes from | Stable through | Changes when |
|---|---|---|---|
| Module name (`definition.xml` `<name>`, the `@Module` in every link, the file name) | The Collection's name at its first saved export, then **remembered per Collection** in `fgu-export.json` beside the database (keyed by the Collection's database id) | Collection renames, every table edit, repeated exports | The person edits it in the review (warned: a different name is a different module to FGU) |
| Table record id (`reference.tables.id-NNNNN`) | `id-` + the table's **database id**, zero-padded to 5 digits (`id-00042`; more digits when needed) | Renames, folder moves, reordering, text/range/dice edits, added or removed tables | Never, for the same library table. A table copied, re-created or imported is a new table with a new id |
| Unique row key | `g` + the row's persistent **RowKey** GUID as 32 lowercase hex digits (spec M5) | Text, range, formatting, link edits, reordering, toggling Unique, saves, upgrades | Replacing all rows by paste, deleting and re-adding a row, importing |

* Database ids are AUTOINCREMENT and never reused within a library, so two tables of one library never share a record id, and a
  deleted table's id never comes back.
* Two Collections of one library can't be saved under the same module name (M13): the export is refused, and a Collection's
  default name avoids names other Collections were saved with.
* Exports are **library-backed only**. A `.tfcollection` file carries positional table ids (`t1`, `t2`…) and no row keys, so a
  direct file export could not keep FGU used state (M8, M14, M17). There is no direct file export in this beta.
* **Known `.tfcollection` limitation:** importing a collection creates new table ids and row keys (Gidubba's 1.4.0 design: an
  imported table is a new table). A module exported after an import therefore has new record ids and keys, and starts its Unique
  tables fresh in existing FGU campaigns, even under the same module name. Nothing tries to work around this (M17). Changing it
  would need a portable-format change (backlog B1/B2), which is out of scope.
* Choose a stable module name without release numbers (e.g. the Tales of Argosa RC2 Collection is saved as
  *Tales of Argosa - Gidubba Tables*): renaming a module later makes it a different module to FGU.
* If `fgu-export.json` is lost, the next export defaults to the Collection's current name; if the Collection was renamed since,
  set the module name back by hand.

## Conversion rules (beta defaults)

* Result sets → result columns; rows split at every boundary of every set; Unique keys per the split-key rule (M9).
* Dice and modifier written as in Gidubba; open-ended rows end at the dice's bounds (exact in CoreRPG).
* d66 → d36 (11 → 1 … 66 → 36), each result prefixed with its d66 number, and a note in the table's Notes.
  Exported as d36 with original d66 labels and equivalent probabilities. In the tested FGU setup, rolls show a total without 3D
  dice animation.
* **Opt-in: "Roll d66 tables as two visible d6 (beta)"** (`VisibleD66`, off by default; remembered per Collection). The
  review requires fresh acknowledgment before saving any module containing visible-d66 tables. A d66 table keeps
  its own ranges and dice (`d66`), and Unique Results 0.10+ rolls it as two d6, tens then units. The rows are the d36 export's
  rows mapped back (d36 1–6 → 11–16): the same splits, cells, links, record ids, table paths and Unique keys, in the same order.
  A first **safety row** (1–10, no keys) reads "Invalid d66 total. Check that visible-d66 support is enabled and that manual
  tens/units entries are valid." It shifts row node names by one, which doesn't affect used state (it is keyed by Unique key).
  The "d66 x–y ·" text prefix is dropped, because the range column shows the d66 numbers. **It requires the extension and does
  not fail safe.** Without the extension FGU rolls one 66-sided die, uniformly 1–66, and rolls of 1–10 show the safety row.
  What the values a d66 can't roll (17–20, 27–30 … 57–60) show depends on row coverage: where no row covers them, FGU prints
  its "Unable to find result row or column" error; where a row's range spans them (e.g. 11–23), they give a plausible-looking
  result with the wrong probabilities. The 36 legal values also show ordinary results. The report carries a module warning, a
  per-table warning and a Notes line. Contract: Unique Results `docs/visible-d66-contract.md`. Live-accepted on 2026-11-20
  with Unique Results 0.10.0. The d36 default was accepted on 2026-11-19 with 0.9.2.
* **Switching modes in an existing campaign** was live-accepted on 2026-12-08 in FGU 5.1.18 with `ArgosaSolo_Test` and
  Unique Results 0.10.0. The synthetic Omens d66 round trip preserved both used keys, refused both used results, and
  kept repeatable results available. Use the same module name and library-backed table and row identities. See BACKLOG #12.
* Gaps and end differences (Clamp off, rows not covering the dice) are **reported per table, never filled**.
* Totals a modifier pushes beyond the dice behave the same in every table (FGU looks them up at the first or last row, as if Clamp
  to Range were on), so they are explained once, in a module-wide warning, not per table.
* Overlapping rows, backwards ranges and empty tables are refused; Unique rows without a key refuse the whole export.
* Links: a resultlink (`reference.tables.id-NNNNN@Module`) for tables in the module; text (`→ Name`) for links to or from
  manual-selection tables, for any link that can lead back to its own table (self-links included, Unique or not), and for links
  to tables outside the module, refused tables, missing or unresolved links.
* Authored `[` that would start a CoreRPG tag gets U+200B after it (every transformation listed per table). Rendering is a live check.
* Inline dice stay text; the opt-in "Let FGU roll inline dice" writes `[2d6+1]`, never for d66 or dice inside authored brackets.
* Descriptions are exported (this exporter only); bold/italic is dropped with a warning; output is chat.
* Every module is read back and validated before it can be saved; the same input and settings give the same bytes.

## Known limitations (after live acceptance)

* d66 tables roll as d36: in the tested FGU setup a roll shows a total without 3D dice animation.
* Visible d66 (opt-in) requires Unique Results 0.10 or later in every campaign that uses the module; a safety row is not a safeguard.
* Unique rows need the Unique Results extension; without it they repeat like ordinary rows.
* Used results carry over only for modules exported from the same Gidubba library under the same module name (see Identity scheme).
* Bold and italic are dropped; results go to chat. Story/parcel output was not tested.
* Manual-selection tables are ordinary rolled tables in FGU; links to or from them, looping links and links outside the module are text.
* Totals a modifier pushes beyond the dice show the first or last row in FGU (one module-wide warning).
* **UR-1 (Unique Results extension, not this exporter):** in ArgosaSolo the table window's "Unique" column heading is clipped. Cosmetic;
  belongs to the Unique Results project. Neither the extension nor the ruleset is changed here.

