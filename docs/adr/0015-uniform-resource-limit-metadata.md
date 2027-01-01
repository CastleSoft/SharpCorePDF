# 0015. Uniform resource-limit metadata and errors

- **Status:** Accepted
- **Recorded:** 2027-01-01

## Context

Issue #84 observed that SharpCorePDF's resource limits were enforced with a mix of exception types and
messages: `PdfSourceFormatException` for source and decode limits, `PdfReadLimitException` for seek
budgets, `InvalidOperationException` for streaming-writer and report quotas, `TimeoutException` for the
report deadline, and facade-only `InvalidOperationException` checks. The limit name was only in the
message text, so a caller could not reliably tell which option to raise or read actual/limit values.

The constraints are additive-only: existing exception types, base classes, messages and catch blocks
must keep working; no default limit changes; cancellation and deadline timeout must stay distinct.

## Decision

Add a uniform metadata contract in `SharpCorePDF.Domain.Exceptions` and attach it to the existing
refusal sites without replacing any exception:

- `PdfLimitInfo` is an immutable record carrying `LimitName`, `Stage`, `Operation`, `SourceName`,
  `ActualValue`, `ConfiguredLimit`, `Unit` and `Remedy`. It is stored in `Exception.Data` under the
  constant key `PdfLimitInfo.DataKey` and retrieved with `PdfLimitInfo.TryGet`/`PdfLimitInfo.Get` for
  any exception. `PdfLimitInfo.Attach` annotates an exception in place.
- `PdfLimitNames` holds the stable machine-readable limit-name constants (the configuring option name,
  for example `MaxSourceBytes`, `MaxWork`, `MaxResources`, `MaxFiles`). `PdfLimitStages` holds the
  stable stage constants (`read.source`, `read.decode`, `read.parse`, `read.pages`, `read.seek`,
  `write.stream`, `report.scan`, `report.plan`, `report.stream`, `facade`). Two option names are shared
  by different families (`MaxPages` in the streaming writer and report layout, `MaxNestingDepth` in the
  engine reader and report flow); `Stage` disambiguates them.
- `PdfException` gains an additive `Limit` property that returns the attached metadata or `null`. BCL
  exceptions (`InvalidOperationException`, `TimeoutException`) keep their exact types and expose the
  same metadata through `PdfLimitInfo.TryGet`.
- Existing messages are unchanged. The metadata is additive and does not alter whether any input
  succeeds or fails, with one documented consistency fix: `PdfEngineOptions.MaxPagesPerSource`, which
  was documented and validated but never enforced, is now enforced during the page tree walk and throws
  the existing `PdfSourceFormatException` with `PdfLimitNames.MaxPagesPerSource` metadata. The decode
  limit reports the bytes observed when the stream crossed `MaxDecodedStreamBytes`.
- The task facade's cumulative limits (`MaxFiles`, `MaxTotalPages`, `MaxTotalInputBytes`) use the same
  contract on `InvalidOperationException`, stage `facade`.
- The streaming report `Deadline` is a timeout: it keeps `TimeoutException` and carries
  `PdfLimitNames.Deadline` with `Unit = "milliseconds"`. A caller-cancelled operation stays
  `OperationCanceledException` and carries no limit metadata.
- Non-error budgets remain non-errors and are documented in `docs/limits.md`: inline payload budget
  (`MaxInlineContentBytes`), form paint/content budget (`PdfWarningKind.FormPaintLimitExceeded`),
  content/page-tree nesting warnings (`ContentNestingTooDeep`, `PageTreeTooDeep`) and merge bookmark
  warnings (`BookmarksTruncated`). Configuration validation errors in `Validate()` methods remain
  argument/configuration errors, not runtime quota refusals.

## Rejected alternatives

- **Replace exception types with a new `PdfLimitException`.** Breaks existing `catch` blocks and
  exception compatibility; rejected.
- **Append metadata to exception messages.** Messages are documented as human text, would grow and
  could break message-stability tests; rejected. Metadata is structured property/data instead.
- **Add an interface implemented by each existing exception type.** `PdfException` property plus
  `Exception.Data` covers both SharpCorePDF exceptions and BCL exceptions such as
  `InvalidOperationException` and `TimeoutException` with one retrieval path and no changes to existing
  base types.
- **Attach metadata to warnings.** Warnings already expose a machine-readable `PdfWarningKind` and are
  not refusals; their budget is documented but not turned into an exception.

## Consequences

- `docs/limits.md` contains the complete inventory of limits, defaults, units, enforcement sites,
  stage names, exception types and metadata values, plus catch/inspect examples.
- All public additions are listed in `SharpCorePDF.Domain/PublicAPI.Unshipped.txt`; no shipped entry
  changes. Existing tests that assert exception types and messages keep passing; new tests cover every
  quota family, boundary success, message/metadata stability and the cancellation/deadline/quota
  distinction.
- The enforcement-point edits are small and additive, so the concurrent reader and streaming/report
  work can merge without changing the contract; any new limit only needs a name constant, a stage and
  an `Attach` call.
