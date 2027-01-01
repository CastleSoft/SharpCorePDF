# Benchmarks

This folder is **not** part of the product solution.

| Project | Solution | Purpose |
| --- | --- | --- |
| `SharpCorePDF.Competitive` | `SharpCorePDF.Competitive.slnx` | Head-to-head correctness and performance against pinned PdfPig, PDFsharp and OpenNetPdf packages |

```powershell
dotnet run -c Release --project .\benchmarks\SharpCorePDF.Competitive -- --help
```

Reports land under `artifacts/competitive/` by default (gitignored). The durable methodology and the
latest interpreted baseline live in [`docs/competitive-scoreboard.md`](../docs/competitive-scoreboard.md),
and the public 1.14.0 comparison report is
[`docs/comparisons/SharpCorePDF-vs-OpenNetPDF-1.14.0.md`](../docs/comparisons/SharpCorePDF-vs-OpenNetPDF-1.14.0.md).
Third-party licence notes for the comparison subjects are in
[`SharpCorePDF.Competitive/THIRD-PARTY.md`](SharpCorePDF.Competitive/THIRD-PARTY.md).

Performance scenarios include cold `text-200-all` and warm `text-200-all-warm` (session open). The
`truetype-text-200-*`, `create-10x20-truetype-lato` and `merge-10x5-truetype` rows are the equal-input
TrueType profile OpenNetPDF 0.1.0 supports. Rows it cannot run on the shared Type1/DejaVu fixtures are
emitted explicitly as `n/a` with the package refusals (PDF-030/PDF-006/PDF-012, no block segmentation
API), never silently replaced with a different fixture. The OpenNetPDF adapter raises the package's work
quotas (`MaxWorkPerOperation`, `MaxLifetimeWork`, extraction `MaxGlyphs`/`MaxTextCodeUnits`) and records
that `ImportPages` has a fixed 10,000,000 AggregateWork budget; see the scoreboard for the exact options.

Switches worth knowing: `--robustness <folder>` runs the opt-in local-corpus leg;
`--robustness-lock <manifest.json>` pins it by SHA-256 (`--write-robustness-lock` writes the manifest once,
locally) and a changed byte is reported as `LockMismatch` without any engine opening the file. The
`text-200-all-<strategy>-alt` rows are named alternate word rules per adapter, never a replacement for
the default extraction row. Correctness reports two box columns: label-convention agreement and a
convention-free IoU, because PdfPig's ink boxes can disagree with the label convention while still
overlapping the characters.

`--engine <name>` runs a single adapter in its own process; with `DOTNET_gcServer=1` that is the
release-cite recipe in `docs/competitive-scoreboard.md`. `text-200-all-blocks-docstrum` compares block
segmentation (each engine's Docstrum) and reports blocks and words inside them, not a word count to line
up with the extraction rows. `scripts/sample-corpus.ps1` rebuilds a deterministic local robustness sample
from repository assets, writes its SHA-256 lock and scores it — synthetic by design, never presented as
an external corpus.
