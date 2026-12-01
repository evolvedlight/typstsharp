# typstsharp

A .NET 11.0 wrapper around the Typst 0.15 rendering stack. The managed layer in `src/typstsharp` calls into the Rust `typst_core` crate via P/Invoke and exposes convenient helpers for C# consumers plus a simple CLI.

Install from [NuGet](https://www.nuget.org/packages/typstsharp). For the latest changes, see our [Release Notes](https://github.com/evolvedlight/typstsharp/blob/develop/RELEASENOTES.md) or [GitHub Releases](https://github.com/evolvedlight/typstsharp/releases).

## Using

A simple example:

```csharp
#:package typstsharp@0.0.8

using typstsharp;

// Direct one-liner compilation
byte[] pdf = TypstCompiler.CompilePdf("= Hello World!");
await File.WriteAllBytesAsync("output.pdf", pdf);

// Or compile and save directly:
// TypstCompiler.CompilePdf("= Hello World!").Save("output.pdf");

Console.WriteLine("PDF generated: output.pdf");

// Open the generated PDF file (works on Windows)
System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("output.pdf") { UseShellExecute = true });
```

A more complicated example where we bulk generate PDFs:
```csharp
#:package typstsharp@0.0.8

using typstsharp;

var typstInput = """
#let (
  first-name,
  points-balance,
) = sys.inputs

#set page(header: align(
  right + bottom,
  text("Logo"),
))
#set text(font: "IBM Plex Sans")

Hello *#first-name,*

You have accrued
#underline[#points-balance]
GlorboCorp Rewards Points
last year!
""";

using var compiler = TypstCompiler.FromSource(typstInput);
Directory.CreateDirectory("output");

var people = new Dictionary<string, int>
{
    ["Alice"] = 1200,
    ["Bob"] = 850,
    ["Charlie"] = 4300,
};

foreach (var (person, balance) in people)
{
    compiler.SetSysInputs(new Dictionary<string, string>
    {
        ["first-name"] = person,
        ["points-balance"] = balance.ToString(),
    });

    await compiler.CompilePdfAsync($"output/output{person}.pdf");
    Console.WriteLine($"PDF generated: output{person}.pdf");
}

System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("output") { UseShellExecute = true });
```

### PDF Standards (Typst 0.15+)
You can export documents using specific PDF standards by passing them to `CompilePdf()`. You can
specify several at once, as long as they agree with each other:

```csharp
using var compiler = TypstCompiler.FromSource("= Archival Document");
var pdf = compiler.CompilePdf(pdfStandards: new[] { "a-2b", "v-1.7" });

await pdf.SaveAsync("archival.pdf");
```

The names are the ones Typst uses: the PDF versions `1.4` to `2.0` (also spelled `v-1.4` to
`v-2.0`), the archival standards `a-1b`, `a-1a`, `a-2b`, `a-2u`, `a-2a`, `a-3b`, `a-3u`, `a-3a`,
`a-4`, `a-4f` and `a-4e`, and the accessibility standard `ua-1`. A combination that contradicts
itself, such as two archival levels or an archival level that does not allow the requested PDF
version, throws rather than falling back to an ordinary PDF.

Archival and accessibility export place requirements on the document itself. The exporter writes
no timestamp, so the document has to carry its own date, and PDF/UA additionally needs a title and
a language:

```csharp
var source = """
    #set document(title: "Statement", date: datetime(year: 2026, month: 1, day: 1))
    #set text(lang: "en")
    = Statement
    """;

using var compiler = TypstCompiler.FromSource(source);
var pdf = compiler.CompilePdf(pdfStandards: new[] { "a-2b", "ua-1" });
```

Conformance is not validated by this library. If you depend on it, check the output with a
validator such as veraPDF as part of your own tests.

### Exporting SVG and PNG Images

You can compile documents directly to SVG (vector) or PNG (raster) images:

#### Single SVG (Equations, Diagrams, Icons)
Typst can tightly fit content onto a single page using `#set page(width: auto, height: auto, margin: ...)`:

```csharp
var mathSnippet = """
#set page(width: auto, height: auto, margin: 5pt)
$ integral_0^infinity e^(-x^2) dif x = sqrt(pi)/2 $
""";

// One-liner: compile and get the SVG string directly
string svg = TypstCompiler.CompileSvg(mathSnippet);

// Or save it to a file
await TypstCompiler.CompileSvg(mathSnippet).SaveAsync("formula.svg");
```

#### Multi-Page SVG / PNG
For multi-page documents, `CompileSvg()` and `CompilePng()` return collection results with one item per page:

```csharp
using var compiler = TypstCompiler.FromSource("= Page 1\n#pagebreak()\n= Page 2");

var svgResult = compiler.CompileSvg();
Console.WriteLine($"Generated {svgResult.Count} SVG pages");
string page1Svg = svgResult[0];
string page2Svg = svgResult[1];

// PNG export with custom PPI (default 144)
var pngResult = compiler.CompilePng(ppi: 300);
byte[] page1Png = pngResult[0];
```

#### Merged SVG
`CompileMergedSvg()` renders every page into a single SVG, stacked top to bottom, like Typst's
`svg_merged` export. The image is as wide as the widest page, and `gapInPoints` sets the distance
between neighbouring pages (default `0`):

```csharp
var source = "= Page 1\n#pagebreak()\n= Page 2";

using var compiler = TypstCompiler.FromSource(source);
string merged = compiler.CompileMergedSvg(gapInPoints: 10);

// Or in one call, saved to a file
await TypstCompiler.CompileMergedSvg(source, gapInPoints: 10).SaveAsync("document.svg");
```

The generic APIs accept it as the `svg-merged` format, e.g. `compiler.Compile("document.svg", "svg-merged", mergedGap: 10)`.

### Zero-copy output

`CompilePdf()` copies the rendered document onto the managed heap, which puts a multi-megabyte PDF on
the large object heap. When the document is only on its way to a file, a response body or an upload,
`CompileToDocument()` hands it over while it is still in the memory Typst allocated:

```csharp
using var compiler = TypstCompiler.FromSource("= Hello World!");
using var document = compiler.CompileToDocument();

ReadOnlySpan<byte> pdf = document.GetOutputSpan();   // no copy
using Stream stream = document.OpenOutputStream();   // no copy, seekable, has a Length
document.WriteOutputToFile("output.pdf");            // native memory straight to a file handle
byte[] copy = document.GetOutputBytes();             // an explicit copy, when you need one
```

The document owns the native memory and must be disposed. Streams from `OpenOutputStream()` keep it
alive and throw once it is disposed, so passing one to an SDK is safe. Spans from `GetOutputSpan()`
do not, so they must not outlive the `using` block.

A document is a list of output buffers rather than pages: PDF and merged SVG export produce one
buffer for the whole document however many pages it has, while PNG and SVG produce one per page.
`OutputCount` says how many there are, and every accessor takes an output index.

### Packages

`packagePath` points the compiler at a directory of Typst packages, laid out as
`<namespace>/<name>/<version>` just like the machine-wide package directory. It is searched first,
and anything not found there still falls back to the machine-wide directories and, for `@preview`,
to a download from Typst Universe.

Pass `includeSystemPackages: false` to drop those fallbacks. Packages then resolve from
`packagePath` alone, an import that is not vendored there fails with `package not found` instead of
being fetched, and compilation never touches the network:

```csharp
var compiler = TypstCompiler.FromFile(
    "label.typ",
    packagePath: Path.Combine(AppContext.BaseDirectory, "TypstPackages"),
    includeSystemPackages: false);
```

This is what an application that ships its packages alongside its binaries wants, and it keeps
builds reproducible: whatever is deployed is exactly what gets compiled.

### High-Concurrency & ASP.NET Core Usage

A single `TypstCompiler` instance is **not thread-safe** (calling it from two threads simultaneously throws `InvalidOperationException`). However:

- **Font discovery and loaded fonts** are automatically cached process-wide per `Fonts` configuration (scanning system fonts takes ~40–70ms on the first compiler created in the process and ~0ms thereafter).
- **Incremental layout and evaluation** are memoised in a process-wide cache (`TypstCompiler.MaxCacheAge`, defaulting to 30 compilations).
- **Parsed template syntax trees and file timestamps** are cached per `TypstCompiler` instance.

For ASP.NET Core and other multi-threaded servers, use **`TypstCompilerPool`** (registered as a singleton). It lazily pools up to `Environment.ProcessorCount` compiler instances, bounds concurrent native compilations so traffic spikes queue cleanly without starving the thread pool, sets `sys.inputs` (or updates source text via `SetSource`) atomically per request, and returns the compiler to the pool before you stream the zero-copy `TypstDocument` to the HTTP response:

```csharp
// Program.cs — register a singleton pool for a template
builder.Services.AddSingleton(_ => TypstCompilerPool.FromFile(
    "templates/invoice.typ",
    root: builder.Environment.ContentRootPath,
    packagePath: Path.Combine(AppContext.BaseDirectory, "TypstPackages"),
    includeSystemPackages: false));

// Endpoint — rent a compiler, render to native memory, and stream directly to Kestrel
app.MapPost("/invoice", async (InvoiceRequest req, TypstCompilerPool pool, HttpContext http, CancellationToken ct) =>
{
    var inputs = new Dictionary<string, string>
    {
        ["customer"] = req.CustomerName,
        ["total"] = req.Total.ToString("F2"),
    };

    using var document = await pool.CompileToDocumentAsync(inputs, cancellationToken: ct);
    http.Response.ContentType = "application/pdf";
    http.Response.ContentLength = document.GetOutputLength();
    await document.CopyOutputToAsync(http.Response.Body, cancellationToken: ct);
});
```

You can also pass structured JSON objects (including nested objects, arrays, numbers, and booleans) directly into `sys.inputs` via `compiler.SetSysInputsJson(json)`, `compiler.SetSysInputs(dto, jsonTypeInfo)`, or `pool.CompileToDocumentWithJsonInputsAsync(json)`, and dynamically update an in-memory compiler's source with incremental re-parsing via `compiler.SetSource(source)` or `pool.CompileSourceToDocumentAsync(source)`.

A cached compiler stays current: every compilation checks the template, its imports and its data
files on disk, so redeploying a template takes effect without restarting the process. The check
is one stat per file the compilation touches, and a file is read again only when its size or
modification time has changed. Two things follow from that. Replace template files atomically,
by writing a temporary file and renaming it, because a compilation that lands halfway through a
plain overwrite renders the half-written file. And a deployment that rewrites a file while keeping
both its size and its modification time, such as a copy that preserves timestamps over a file of
the same length, is not noticed; a file modified within the last two seconds is always read, so
an ordinary write is safe even on file systems with coarse timestamps.

### Memory held by the compilation cache

Typst memoises its work in an incremental compilation cache, which is what makes a second compile of
the same template fast. The cache is shared by every compiler in the process, and after each
compilation it is trimmed to what one of the last `TypstCompiler.MaxCacheAge` compilations (30 by
default) used. On a server with high concurrency or many distinct templates, you can increase
`TypstCompiler.MaxCacheAge` (e.g. `64` or `128`) so concurrent compilations do not prematurely
evict each other's cached results, or lower it in memory-constrained environments.

What the cache holds grows with the size of the documents, so a process that occasionally compiles a
document of a few thousand pages keeps memory in proportion to it until `MaxCacheAge` more
compilations have passed. Under a memory limit, a handful of large documents in a row can be enough
to exceed it.

Clear the cache after an unusually large compilation to release that memory at once:

```csharp
using (var document = compiler.CompileToDocument())
{
    document.CopyOutputTo(destination);
}

TypstCompiler.EvictCache();
```

`EvictCache()` clears the cache completely. Because the cache belongs to the process rather than to a
compiler, that includes the results of every other compiler, in every other component that uses
typstsharp: the next compilation of each template starts cold. Call it after large documents rather
than after every compilation. It is safe to call while other threads compile. They lose cached
results and compute them again, and documents already compiled stay valid.

On Linux with glibc (`linux-x64`, `linux-arm64`), `EvictCache()` also returns the freed memory to
the operating system with `malloc_trim(0)`, which trims the native heap of the whole process, not
only typstsharp's. `EvictCache(maxAge)` with a `maxAge` above `0` does not. Clearing the cache does
not lower the peak of a single compilation: to bound that, split a large document into several
smaller ones and clear the cache between them.

## Supported Platforms & NuGet Packages

[`typstsharp`](https://www.nuget.org/packages/typstsharp) ships as a small managed package that depends on per-architecture native runtime packages.

- `typstsharp.runtime.win-x64`
- `typstsharp.runtime.win-arm64`
- `typstsharp.runtime.linux-x64` (glibc 2.28+ — Ubuntu, Debian, Fedora, RHEL, Amazon Linux, etc.)
- `typstsharp.runtime.linux-arm64` (glibc 2.28+ — Ubuntu ARM64, Debian ARM64, AWS Graviton, etc.)
- `typstsharp.runtime.linux-musl-x64` (Alpine Linux / musl)
- `typstsharp.runtime.linux-musl-arm64` (Alpine Linux ARM64 / musl)
- `typstsharp.runtime.osx-arm64`

You only need to install the main `typstsharp` package. Portable builds (`dotnet run`, `dotnet test`, file-based apps) pick up your host platform's native binary automatically, and RID-specific publishes (`dotnet publish -r <rid>`) automatically include only the native library for that target runtime.

## Prerequisites

- [.NET SDK 11.0](https://dotnet.microsoft.com/) – required to build the managed projects.
- [Rust toolchain](https://www.rust-lang.org/tools/install) (with `cargo`) – **only required if you are building the project from source.** The NuGet packages include pre-compiled native binaries.

## Building

```pwsh
# from the repository root
 dotnet build typstsharp.slnx
```

The build will automatically:

1. Run `cargo rustc --release --crate-type cdylib` on `src/typst_core` for the host runtime identifier (RID).
2. Copy the native binary for the host architecture to the output directory of any project referencing `typstsharp`, ensuring it is available for local runs and tests.

You can override the target runtime by setting the `RustTargets` property (e.g., `dotnet build -p:RustTargets=osx-arm64`), or skip the Rust build when only compiling/packing the managed assembly (`-p:SkipRustBuild=true`):

```bash
# Pack the managed package (depends on the per-RID runtime packages)
dotnet pack src/typstsharp/typstsharp.csproj -c Release -p:SkipRustBuild=true -o artifacts

# Pack a native runtime package for a specific RID (e.g. linux-x64, linux-arm64, linux-musl-x64, linux-musl-arm64, win-x64, win-arm64, osx-arm64)
dotnet pack src/typstsharp.runtime/typstsharp.runtime.csproj -c Release -p:RuntimeRid=osx-arm64 -o artifacts
```

## Verifying the CLI

```pwsh
# after a successful build
 dotnet run --project src/typstsharp.cli/typstsharp.cli.csproj
```

Because the Rust binary is registered as a runtime asset, `typst_core.dll`, `libtypst_core.so`, or `libtypst_core.dylib` will appear beside the CLI executable automatically.

## Notes

- If you need to inspect the generated P/Invoke bindings, see `src/typstsharp/Bindings.g.cs` (created via `csbindgen` during the Rust build script).
- The native Rust layer is responsible for memory management of the Typst world. The `TypstCompiler` class is `IDisposable` and should be properly disposed to release native resources.
