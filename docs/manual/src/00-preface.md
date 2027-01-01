# Preface

SharpCorePDF is a PDF **creation, editing and reading** library for .NET. It merges PDF documents,
reads the images, text, annotations, forms and bookmarks they already contain, writes fixed-position
pages from nothing, and changes the assembly of an existing document — which pages it has, in what
order and with what rotation. It does all of that without calling a native library, a command line
tool or a third-party PDF engine.

This manual describes version **1.15.0** of the library. It is written for the developer who has to ship a
feature, not only for the developer who wants to read source code: every chapter explains the behaviour you
can rely on, the behaviour you should not rely on, and the code that exercises it.

## Who this manual is for

You will get the most out of it if you are comfortable with C#, asynchronous methods and dependency
injection. No knowledge of the PDF specification is assumed. Where a term from the specification
matters — outline, page label, document information, security handler — the chapter explains it in the
terms a caller needs, and stops there.

## How the manual is organised

The first four chapters are the shortest path to a working merge:

- **Chapter 1** describes what the library does and the guarantees it makes.
- **Chapter 2** states, just as plainly, what it does not do.
- **Chapter 3** installs the package, merges three documents and shows how to publish the result with
  Native AOT.
- **Chapter 4** explains the merge plan, the object at the centre of the API.

Chapters 5 to 10 cover one part of the API each: page selection, output options, encryption,
inspection, errors and warnings, and dependency injection. Chapters 11 to 14 are for readers who want
to understand the design, write a page that did not exist, need a recipe they can adapt, or change the
assembly of an existing document: the architecture, authoring, a cookbook, then editing. Chapters 15 to 19
continue authoring: Chapter 15 is the shape surface — lines, rectangles, ellipses, paths, fill and stroke
in a device or a named colour space, clipping and transforms — Chapter 16 is text layout, which measures a
line, wraps a paragraph into a column and draws the result, Chapter 17 is the image formats, what is read
out of each file and what each one is refused for, Chapter 18 is annotations, which are drawn over a page
rather than into it, and Chapter 19 is forms: the field model, filling by name, reset and flatten.

Chapters 20 to 22 cover the reading surface that turns a page into data a program can use: extraction and
its four export formats, the layout analysis that decides what a block is and which block is read first,
and the object graph and content operators that describe the file itself. Chapters 23 and 24 cover the
trust surface: digital signatures and archival (PDF/A) output. Chapter 25 turns the lens on this book: the
converter that reads these chapters, the browser that lays the pages out, and the finishing pass this
library writes. Chapter 26 is the font inspector: the fonts a document uses and whether each program travels with it. Chapter 27 is the image decoders of the read side: the filters that turn a payload into pixels, and the bounds and hardening that keep an untrusted file from reading as an instruction to allocate. Chapter 28 is the optional paginated report layer: paragraphs, rich flowable content, styled visual tables, page templates and composition blocks flow across pages with repeating headers, page bands and deterministic bounded-memory streaming. Chapter 29 gathers the four task-focused quickstarts: merge with a logo cover page, large-file low-memory reading, large-report streaming and package/API selection.

**This edition describes `1.15.0`, and every chapter describes what the package ships.** Since `1.4.0` the
changes a caller can see in the API are additive: a page can paint in a colour space the caller names
(Chapter 15), the layout reader can read a page as horizontal row bands for a document known to be a table
(Chapter 21), and a session keeps one parse open across several questions about the same document
(Chapter 20). `1.6.0` added the level-U PDF/A profiles, a caller-supplied output intent and the font
inspector (Chapter 26); `1.7.0` added the stationery plan — a background template per page range, with a
default — and the overlay and underlay layers it builds on (Chapter 14); `1.8.0` adds the one-call diagnostics report (Chapter 8), PDF/A-4 (Chapter 24), the image decoders that turn RunLength, CCITT and JPEG payloads into pixels, and the bounds and hardening that make reading an untrusted file safe (Chapter 27); `1.9.0` recognises `JPXDecode` and frames it before any sample is decoded, so a document's JPEG 2000 geometry, components and precision are known and a broken codestream is reported as damage rather than as a filter the library does not decode (Chapter 27), and it moves every external package to its current release; `1.10.0` decodes the reversible JPEG 2000 codestream
`JPXDecode` names, so an archival document's image arrives as pixels and a codestream in a form that is not
reconstructed yet is named as such rather than folded into damage (Chapter 27); `1.11.0` completes the image
decoders — the JPEG 2000 wavelets, colour transforms and the lossy path, and JBIG2 generic regions, symbol
dictionaries, text regions, refinement, composition and globals (Chapter 27) — and reads the rest of the PDF/A
preflight limits (Chapter 24); `1.12.0` closes the distance to the reference validator — measured with
veraPDF 1.30.4 over its corpus of 2,074 files, no converted document is rejected and 15 conforming ones are
refused (Chapter 24) — and adds `PdfSignatureProblemKind.TimestampTrustUnsupported`, so a caller who asks for a
timestamp to be checked is told that it was not (Chapter 23); `1.13.0` adds content-stream compression and a
forward-only streaming writer for fixed-position authoring (Chapter 12), an optional paginated report flow
layout for paragraphs and simple tables (Chapter 28), and an opt-in seek-based lazy read path through
positioned reads and a bounded page cache (Chapters 8, 10 and 11); `1.14.0` adds rich flowable report content
(inline styled runs, lists, columns, callouts, figures, summary panels, rules, footnotes, anchors, links and a
two-pass table of contents), styled visual report tables (fills, borders, spans, images and auto/fixed/weighted
columns), report page templates with sections, closing and composition blocks, and bounded-memory streaming
report rendering with deterministic page numbers, links, outlines and XMP (Chapters 12 and 28); `1.15.0` adds the task-oriented `PdfTasks` facade, uniform `PdfLimitInfo` metadata on every quota refusal (Chapter 9), task-focused quickstarts (Chapter 29), automatic seek-based reading for large seekable sources (Chapters 8, 10 and 11), bounded full-read materialization and lazy incremental edits, adaptive compression of navigation and report streams with lower in-memory and streaming allocations, and memory/large-file budget gates (Chapters 12 and 28), and resolves the SonarCloud code-quality findings through behaviour-preserving refactorings with no public API, layout output, pagination, link/outline or deterministic-byte changes. Chapters 16 to 19 were written
while `1.1.0` was the package on the feed, and each of their heads used to say which part of its surface
`1.1.0` already carried; they now describe the surface as it stands. The numbers are kept rather than
reassigned so that a cross-reference in one edition keeps pointing at the same chapter in the next.

You do not have to read the chapters in order. Each one starts from a complete example and refers to
earlier chapters only for background.

## Conventions

**Page numbers are one-based.** Page 1 is the first page of a document, and every page number that
crosses the API — in a page selection, in `PdfPageInfo.Number`, in an error message — is one-based.
The PDF format itself numbers objects from zero internally; that detail never reaches you.

**Code is complete enough to compile.** Snippets omit `using` directives and surrounding class
declarations when they are obvious, but every method call, property and argument name is the one in
the documented API. The cookbook contains full methods for the recipes that need more than a fragment.

**Warnings are not errors.** A document that was repaired while being read still merges. A chapter
that had to drop a bookmark still produces a result. Whenever the library makes such a decision it
records a `PdfWarning`, and Chapter 9 explains which warnings mean what. Treat the `Kind` of a warning
as the contract, never the wording of its message.

**The manual is built from Markdown.** The chapters in `docs/manual/src` are the source of both the
GitHub documentation and the PDF. If you find a discrepancy between this text and the code, the code
is the source of truth; please open an issue so the text can be corrected. Chapter 25 describes how those
files become the PDF you are reading.

> **Version note.** This manual is written against 1.15.0. The public API is covered by an approved snapshot
> in each project, so a change to a public member is a deliberate, reviewed event rather than an accident of
> a refactoring. Code that compiles against `1.14.0` keeps compiling across this minor release — every addition
> is additive — and the changelog records every addition and every change of behaviour.

## What you need

- The .NET SDK that can target **.NET 10** or **.NET 11**. The packages ship assemblies for both.
- A PDF to merge. Any reader can produce one; the tests use documents written by a different producer
  precisely so that the library is not tested only against its own output.
- For a Native AOT publish: the C toolchain the platform needs — clang on Linux, the Visual C++ build
  tools on Windows — as Chapter 3 describes.
- For building this manual: the .NET SDK and Chrome or Edge, and nothing else. Chapter 25 describes the
  build. That is a maintainer concern, not a requirement of the library.
