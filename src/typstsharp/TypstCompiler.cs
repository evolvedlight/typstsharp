using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace typstsharp;

/// <summary>
/// The fonts a compiler can use: the fonts installed on the system, if included, the fonts
/// embedded in Typst, and those found in <paramref name="FontPaths"/>.
/// </summary>
/// <param name="IncludeSystemFonts">Whether the fonts installed on the system are available.</param>
/// <param name="FontPaths">Directories searched recursively for additional fonts.</param>
/// <remarks>
/// Fonts are discovered the first time a compiler with a given combination of these settings is
/// created, and every later compiler with the same settings shares that discovery and the fonts it
/// has loaded. A font installed or added to one of the directories afterwards is not seen until the
/// process restarts. Loaded fonts stay in memory for the life of the process.
/// </remarks>
public record Fonts(
    bool IncludeSystemFonts = true,
    IEnumerable<string>? FontPaths = null
);

public class TypstCompiler : IDisposable
{
    public static string EmptyDictionaryJson => "{}";
    private unsafe CsBindgen.Compiler* _compiler;
    private int _disposed;
    private int _inUse;
    private static readonly JsonSerializerOptions sourceGenOptions = new()
    {
        TypeInfoResolver = SourceGenerationContext.Default
    };

    /// <summary>
    /// Initializes a new instance of the <see cref="TypstCompiler"/> class.
    /// </summary>
    /// <param name="inputPath">The path to the Typst source file to compile.</param>
    /// <param name="fonts">Font settings, including system fonts and custom font paths.</param>
    /// <param name="sysInputs">Initial system inputs (legacy, prefer SetSysInputs).</param>
    /// <param name="root">Root directory.</param>
    /// <param name="packagePath">Directory that packages are resolved from, in place of the machine-wide package directory.</param>
    /// <param name="includeSystemPackages">
    /// Whether the machine-wide package directories and the Typst Universe registry may be used.
    /// Pass <c>false</c> together with <paramref name="packagePath"/> to resolve packages only from
    /// that directory, which keeps compilation off the network.
    /// </param>
    /// <exception cref="Exception">Thrown when the Typst compiler fails to initialize.</exception>
    /// <remarks>
    /// The compiler may be kept and compiled repeatedly, which is what makes its incremental
    /// cache worthwhile. Each compilation reads the file, and everything it imports, from disk
    /// again, so a template rewritten underneath a running process takes effect. Write templates
    /// atomically: a compilation that lands halfway through a plain overwrite renders whatever
    /// the file held at that moment.
    /// </remarks>
    public TypstCompiler(string inputPath, Fonts? fonts = null, IDictionary<string, string>? sysInputs = null, string? root = null, string? packagePath = null, bool includeSystemPackages = true)
        : this(inputPath, null, fonts, sysInputs, root, packagePath, includeSystemPackages)
    {
    }

    /// <summary>
    /// Creates a new <see cref="TypstCompiler"/> from a source string.
    /// </summary>
    /// <param name="source">The Typst source code.</param>
    /// <param name="fonts">Font settings.</param>
    /// <param name="sysInputs">System inputs.</param>
    /// <param name="root">Root directory.</param>
    /// <param name="packagePath">Directory that packages are resolved from, in place of the machine-wide package directory.</param>
    /// <param name="includeSystemPackages">
    /// Whether the machine-wide package directories and the Typst Universe registry may be used.
    /// Pass <c>false</c> together with <paramref name="packagePath"/> to resolve packages only from
    /// that directory, which keeps compilation off the network.
    /// </param>
    /// <returns>A new <see cref="TypstCompiler"/> instance.</returns>
    public static TypstCompiler FromSource(string source, Fonts? fonts = null, IDictionary<string, string>? sysInputs = null, string? root = null, string? packagePath = null, bool includeSystemPackages = true)
    {
        return new TypstCompiler(null, source, fonts, sysInputs, root, packagePath, includeSystemPackages);
    }

    /// <summary>
    /// Creates a new <see cref="TypstCompiler"/> from a file path.
    /// </summary>
    /// <param name="path">The path to the Typst file.</param>
    /// <param name="fonts">Font settings.</param>
    /// <param name="sysInputs">System inputs.</param>
    /// <param name="root">Root directory.</param>
    /// <param name="packagePath">Directory that packages are resolved from, in place of the machine-wide package directory.</param>
    /// <param name="includeSystemPackages">
    /// Whether the machine-wide package directories and the Typst Universe registry may be used.
    /// Pass <c>false</c> together with <paramref name="packagePath"/> to resolve packages only from
    /// that directory, which keeps compilation off the network.
    /// </param>
    /// <returns>A new <see cref="TypstCompiler"/> instance.</returns>
    /// <remarks>
    /// The compiler may be kept and compiled repeatedly, which is what makes its incremental
    /// cache worthwhile. Each compilation reads the file, and everything it imports, from disk
    /// again, so a template rewritten underneath a running process takes effect. Write templates
    /// atomically: a compilation that lands halfway through a plain overwrite renders whatever
    /// the file held at that moment.
    /// </remarks>
    public static TypstCompiler FromFile(string path, Fonts? fonts = null, IDictionary<string, string>? sysInputs = null, string? root = null, string? packagePath = null, bool includeSystemPackages = true)
    {
        return new TypstCompiler(path, null, fonts, sysInputs, root, packagePath, includeSystemPackages);
    }

    /// <summary>
    /// Compiles Typst source code directly to a PDF.
    /// </summary>
    /// <param name="source">The Typst source code.</param>
    /// <param name="fonts">Font settings.</param>
    /// <param name="sysInputs">System inputs.</param>
    /// <param name="root">Root directory.</param>
    /// <param name="packagePath">Directory that packages are resolved from.</param>
    /// <param name="includeSystemPackages">Whether machine-wide package directories and Typst Universe registry may be used.</param>
    /// <param name="pdfStandards">Optional PDF standards (e.g. "a-2b", "v-1.7").</param>
    /// <returns>A <see cref="PdfResult"/> containing the PDF bytes and any warnings.</returns>
    public static PdfResult CompilePdf(
        string source,
        Fonts? fonts = null,
        IDictionary<string, string>? sysInputs = null,
        string? root = null,
        string? packagePath = null,
        bool includeSystemPackages = true,
        IEnumerable<string>? pdfStandards = null)
    {
        using var compiler = FromSource(source, fonts, sysInputs, root, packagePath, includeSystemPackages);
        return compiler.CompilePdf(pdfStandards);
    }

    /// <summary>
    /// Compiles a Typst source file directly to a PDF.
    /// </summary>
    /// <param name="path">The path to the Typst file.</param>
    /// <param name="fonts">Font settings.</param>
    /// <param name="sysInputs">System inputs.</param>
    /// <param name="root">Root directory.</param>
    /// <param name="packagePath">Directory that packages are resolved from.</param>
    /// <param name="includeSystemPackages">Whether machine-wide package directories and Typst Universe registry may be used.</param>
    /// <param name="pdfStandards">Optional PDF standards (e.g. "a-2b", "v-1.7").</param>
    /// <returns>A <see cref="PdfResult"/> containing the PDF bytes and any warnings.</returns>
    public static PdfResult CompilePdfFromFile(
        string path,
        Fonts? fonts = null,
        IDictionary<string, string>? sysInputs = null,
        string? root = null,
        string? packagePath = null,
        bool includeSystemPackages = true,
        IEnumerable<string>? pdfStandards = null)
    {
        using var compiler = FromFile(path, fonts, sysInputs, root, packagePath, includeSystemPackages);
        return compiler.CompilePdf(pdfStandards);
    }

    /// <summary>
    /// Compiles Typst source code directly to SVG format.
    /// </summary>
    /// <param name="source">The Typst source code.</param>
    /// <param name="ppi">The pixels per inch for raster assets in the SVG.</param>
    /// <param name="fonts">Font settings.</param>
    /// <param name="sysInputs">System inputs.</param>
    /// <param name="root">Root directory.</param>
    /// <param name="packagePath">Directory that packages are resolved from.</param>
    /// <param name="includeSystemPackages">Whether machine-wide package directories and Typst Universe registry may be used.</param>
    /// <returns>A <see cref="SvgResult"/> containing SVG string per page and any warnings.</returns>
    public static SvgResult CompileSvg(
        string source,
        float ppi = 144.0f,
        Fonts? fonts = null,
        IDictionary<string, string>? sysInputs = null,
        string? root = null,
        string? packagePath = null,
        bool includeSystemPackages = true)
    {
        using var compiler = FromSource(source, fonts, sysInputs, root, packagePath, includeSystemPackages);
        return compiler.CompileSvg(ppi);
    }

    /// <summary>
    /// Compiles a Typst source file directly to SVG format.
    /// </summary>
    /// <param name="path">The path to the Typst file.</param>
    /// <param name="ppi">The pixels per inch for raster assets in the SVG.</param>
    /// <param name="fonts">Font settings.</param>
    /// <param name="sysInputs">System inputs.</param>
    /// <param name="root">Root directory.</param>
    /// <param name="packagePath">Directory that packages are resolved from.</param>
    /// <param name="includeSystemPackages">Whether machine-wide package directories and Typst Universe registry may be used.</param>
    /// <returns>A <see cref="SvgResult"/> containing SVG string per page and any warnings.</returns>
    public static SvgResult CompileSvgFromFile(
        string path,
        float ppi = 144.0f,
        Fonts? fonts = null,
        IDictionary<string, string>? sysInputs = null,
        string? root = null,
        string? packagePath = null,
        bool includeSystemPackages = true)
    {
        using var compiler = FromFile(path, fonts, sysInputs, root, packagePath, includeSystemPackages);
        return compiler.CompileSvg(ppi);
    }

    /// <summary>
    /// Compiles Typst source code to a single SVG holding every page, stacked top to bottom.
    /// </summary>
    /// <param name="source">The Typst source code.</param>
    /// <param name="gapInPoints">The distance between neighbouring pages, in points.</param>
    /// <param name="fonts">Font settings.</param>
    /// <param name="sysInputs">System inputs.</param>
    /// <param name="root">Root directory.</param>
    /// <param name="packagePath">Directory that packages are resolved from.</param>
    /// <param name="includeSystemPackages">Whether machine-wide package directories and Typst Universe registry may be used.</param>
    /// <returns>A <see cref="SvgResult"/> containing the merged SVG as its only page, and any warnings.</returns>
    public static SvgResult CompileMergedSvg(
        string source,
        float gapInPoints = 0f,
        Fonts? fonts = null,
        Dictionary<string, string>? sysInputs = null,
        string? root = null,
        string? packagePath = null,
        bool includeSystemPackages = true)
    {
        using var compiler = FromSource(source, fonts, sysInputs, root, packagePath, includeSystemPackages);
        return compiler.CompileMergedSvg(gapInPoints);
    }

    /// <summary>
    /// Compiles a Typst source file to a single SVG holding every page, stacked top to bottom.
    /// </summary>
    /// <param name="path">The path to the Typst file.</param>
    /// <param name="gapInPoints">The distance between neighbouring pages, in points.</param>
    /// <param name="fonts">Font settings.</param>
    /// <param name="sysInputs">System inputs.</param>
    /// <param name="root">Root directory.</param>
    /// <param name="packagePath">Directory that packages are resolved from.</param>
    /// <param name="includeSystemPackages">Whether machine-wide package directories and Typst Universe registry may be used.</param>
    /// <returns>A <see cref="SvgResult"/> containing the merged SVG as its only page, and any warnings.</returns>
    public static SvgResult CompileMergedSvgFromFile(
        string path,
        float gapInPoints = 0f,
        Fonts? fonts = null,
        Dictionary<string, string>? sysInputs = null,
        string? root = null,
        string? packagePath = null,
        bool includeSystemPackages = true)
    {
        using var compiler = FromFile(path, fonts, sysInputs, root, packagePath, includeSystemPackages);
        return compiler.CompileMergedSvg(gapInPoints);
    }

    /// <summary>
    /// Compiles Typst source code directly to PNG format.
    /// </summary>
    /// <param name="source">The Typst source code.</param>
    /// <param name="ppi">The pixels per inch resolution for the PNG export.</param>
    /// <param name="fonts">Font settings.</param>
    /// <param name="sysInputs">System inputs.</param>
    /// <param name="root">Root directory.</param>
    /// <param name="packagePath">Directory that packages are resolved from.</param>
    /// <param name="includeSystemPackages">Whether machine-wide package directories and Typst Universe registry may be used.</param>
    /// <returns>A <see cref="PngResult"/> containing PNG bytes per page and any warnings.</returns>
    public static PngResult CompilePng(
        string source,
        float ppi = 144.0f,
        Fonts? fonts = null,
        IDictionary<string, string>? sysInputs = null,
        string? root = null,
        string? packagePath = null,
        bool includeSystemPackages = true)
    {
        using var compiler = FromSource(source, fonts, sysInputs, root, packagePath, includeSystemPackages);
        return compiler.CompilePng(ppi);
    }

    /// <summary>
    /// Compiles a Typst source file directly to PNG format.
    /// </summary>
    /// <param name="path">The path to the Typst file.</param>
    /// <param name="ppi">The pixels per inch resolution for the PNG export.</param>
    /// <param name="fonts">Font settings.</param>
    /// <param name="sysInputs">System inputs.</param>
    /// <param name="root">Root directory.</param>
    /// <param name="packagePath">Directory that packages are resolved from.</param>
    /// <param name="includeSystemPackages">Whether machine-wide package directories and Typst Universe registry may be used.</param>
    /// <returns>A <see cref="PngResult"/> containing PNG bytes per page and any warnings.</returns>
    public static PngResult CompilePngFromFile(
        string path,
        float ppi = 144.0f,
        Fonts? fonts = null,
        IDictionary<string, string>? sysInputs = null,
        string? root = null,
        string? packagePath = null,
        bool includeSystemPackages = true)
    {
        using var compiler = FromFile(path, fonts, sysInputs, root, packagePath, includeSystemPackages);
        return compiler.CompilePng(ppi);
    }

    /// <summary>
    /// Gets or sets the maximum age (in compilations across the process) that entries in Typst's
    /// process-global incremental compilation cache survive without being used. Defaults to 30.
    /// </summary>
    /// <remarks>
    /// <para>
    /// After each compilation, Typst ages the process-global cache by one generation and drops
    /// entries that have not been hit within the last <see cref="MaxCacheAge"/> compilations.
    /// Because the cache and its generation counter are shared across every <see cref="TypstCompiler"/>
    /// and thread in the process, concurrent worker threads or multiple distinct templates advance
    /// the counter together.
    /// </para>
    /// <para>
    /// Increase this value on servers with high concurrency or many distinct templates so that
    /// concurrent compilations do not prematurely evict each other's cached results. Lower it in
    /// memory-constrained environments, or set it to <c>0</c> to disable retention across compilations.
    /// </para>
    /// </remarks>
    public static int MaxCacheAge
    {
        get => checked((int)CsBindgen.NativeMethods.get_max_cache_age());
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            CsBindgen.NativeMethods.set_max_cache_age((nuint)value);
        }
    }

    /// <summary>
    /// Clears Typst's incremental compilation cache, which every compiler in the process shares,
    /// and releases the memory it holds.
    /// </summary>
    /// <exception cref="InvalidOperationException">Thrown if the native eviction failed.</exception>
    /// <remarks>
    /// <para>
    /// The cache is what makes recompiling a template fast. Every compilation trims it on the way
    /// out, keeping whatever was used within the last <see cref="MaxCacheAge"/> compilations (30 by
    /// default). How much it holds grows with the size of the documents compiled, so an unusually
    /// large document, such as one of a few thousand pages, can hold on to gigabytes of native
    /// memory until <see cref="MaxCacheAge"/> more compilations have passed. Call this right after
    /// such a compilation to release that memory at once.
    /// </para>
    /// <para>
    /// On Linux with glibc, the freed memory is also returned to the operating system. glibc would
    /// otherwise keep it, and the process would stay as large as the compilation that filled the
    /// cache. That trims the native heap of the whole process, not only what typstsharp allocated.
    /// Neither lowers the peak of a single compilation, which grows with the size of the document.
    /// </para>
    /// <para>
    /// The next compilation does the work it did the first time, for every compiler in the process,
    /// so calling this after every compilation gives up most of the benefit of reusing a compiler.
    /// The sources and fonts a compiler has loaded are kept.
    /// </para>
    /// <para>
    /// It is safe to call from any thread, also while other compilations run: they recompute what
    /// they lose, and their output is unaffected. Documents that have already been compiled own
    /// their memory and stay valid.
    /// </para>
    /// </remarks>
    public static void EvictCache() => EvictCache(0);

    /// <summary>
    /// Trims Typst's process-global incremental compilation cache, dropping every cached result
    /// that has not been used within the last <paramref name="maxAge"/> compilations.
    /// </summary>
    /// <param name="maxAge">
    /// The maximum number of compilations an unused cache entry may survive. Pass <c>0</c> to
    /// clear the cache completely.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">Thrown if <paramref name="maxAge"/> is negative.</exception>
    /// <exception cref="InvalidOperationException">Thrown if the native eviction failed.</exception>
    /// <remarks>
    /// Only <c>0</c> also returns the freed memory to the operating system on Linux with glibc, as
    /// <see cref="EvictCache()"/> does. Any other value leaves it with the allocator.
    /// </remarks>
    public static void EvictCache(int maxAge)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxAge);
        if (!CsBindgen.NativeMethods.evict_cache_with_max_age((nuint)maxAge))
        {
            throw new InvalidOperationException("Typst failed to evict its compilation cache.");
        }
    }

    private unsafe TypstCompiler(string? inputPath, string? inputSource, Fonts? fonts, IDictionary<string, string>? sysInputs, string? root, string? packagePath = null, bool includeSystemPackages = true)
    {
        fonts ??= new Fonts();
        var fontPaths = fonts.FontPaths ?? [];
        bool ignoreSystemFonts = !fonts.IncludeSystemFonts;
        bool ignoreSystemPackages = !includeSystemPackages;

        if (string.IsNullOrWhiteSpace(root) && !string.IsNullOrWhiteSpace(inputPath) && Path.IsPathRooted(inputPath))
        {
            root = Path.GetDirectoryName(inputPath);
        }

        // These pointers are native memory that the finally block below releases, so they are
        // declared out here and allocated inside the try. Allocating them before it would leak
        // whatever had been allocated already if a later step threw, and several steps can:
        // fontPaths may be a lazy sequence supplied by the caller, and sysInputs is serialized.
        IntPtr inputPathPtr = IntPtr.Zero;
        IntPtr inputSourcePtr = IntPtr.Zero;
        IntPtr rootPtr = IntPtr.Zero;
        IntPtr[] fontPathPtrs = [];
        IntPtr packagePathPtr = IntPtr.Zero;
        IntPtr sysInputsPtr = IntPtr.Zero;
        nuint inputSourceLen = 0;

        try
        {
            if (inputPath != null)
            {
                inputPathPtr = Marshal.StringToCoTaskMemUTF8(inputPath);
            }

            // The source goes over as raw UTF-8 bytes with an explicit length. A Typst
            // document may contain NUL bytes, and a NUL-terminated string would be
            // silently truncated at the first one.
            if (inputSource != null)
            {
                // Encoding straight into native memory keeps a document-sized array off the managed
                // heap; a source of any size would otherwise be copied there, and a large one would
                // land on the large object heap, only to be garbage as soon as the call returns.
                int byteCount = Encoding.UTF8.GetByteCount(inputSource);

                // A null pointer reads as "no source at all" on the native side, so an empty
                // document still needs one real byte behind the pointer; the length stays 0.
                inputSourcePtr = Marshal.AllocCoTaskMem(byteCount == 0 ? 1 : byteCount);
                int written = 0;
                if (byteCount > 0)
                {
                    fixed (char* chars = inputSource)
                    {
                        written = Encoding.UTF8.GetBytes(chars, inputSource.Length, (byte*)inputSourcePtr, byteCount);
                    }
                }

                // The length comes from the encode rather than the count, so the native side can
                // never be handed a length that reaches past what was written.
                inputSourceLen = (nuint)written;
            }

            if (!string.IsNullOrWhiteSpace(root))
            {
                rootPtr = Marshal.StringToCoTaskMemUTF8(root);
            }

            var fontPathsList = fontPaths.ToList();
            fontPathPtrs = new IntPtr[fontPathsList.Count];
            for (int i = 0; i < fontPathPtrs.Length; i++)
            {
                fontPathPtrs[i] = Marshal.StringToCoTaskMemUTF8(fontPathsList[i]);
            }

            if (packagePath != null)
            {
                packagePathPtr = Marshal.StringToCoTaskMemUTF8(packagePath);
            }

            var sysInputsJson = sysInputs == null ? "{}" : JsonSerializer.Serialize<IDictionary<string, string>>(sysInputs, sourceGenOptions);
            sysInputsPtr = Marshal.StringToCoTaskMemUTF8(sysInputsJson);

            fixed (IntPtr* fontPathsRawPtr = fontPathPtrs)
            {
                IntPtr* fontPathsPtr = fontPathPtrs.Length == 0 ? null : fontPathsRawPtr;
                _compiler = CsBindgen.NativeMethods.create_compiler(
                    (byte*)rootPtr,
                    (byte*)inputPathPtr,
                    (byte*)inputSourcePtr,
                    inputSourceLen,
                    (byte**)fontPathsPtr,
                    (nuint)fontPathPtrs.Length,
                    (byte*)packagePathPtr,
                    (byte*)sysInputsPtr,
                    ignoreSystemFonts,
                    ignoreSystemPackages);
            }

            if (_compiler == null)
            {
                throw new Exception("Failed to create Typst compiler.");
            }
        }
        finally
        {
            // A throw part way through leaves some of these null, and the font path array only
            // partly filled. FreeCoTaskMem ignores a null pointer, so the loop needs no guard.
            if (rootPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(rootPtr);
            if (inputPathPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(inputPathPtr);
            if (inputSourcePtr != IntPtr.Zero) Marshal.FreeCoTaskMem(inputSourcePtr);
            foreach (var ptr in fontPathPtrs) Marshal.FreeCoTaskMem(ptr);
            if (packagePathPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(packagePathPtr);
            if (sysInputsPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(sysInputsPtr);
        }
    }

    /// <summary>
    /// Compiles the Typst document and hands back the rendered output while it is still in the memory
    /// the native library allocated, without copying it onto the managed heap. The caller decides
    /// whether the bytes are ever copied.
    /// </summary>
    /// <param name="format">
    /// The output format: "pdf", "png", "svg", or "svg-merged" for a single SVG holding every page.
    /// </param>
    /// <param name="ppi">The pixels per inch used for raster output.</param>
    /// <param name="pdfStandards">Optional PDF standards (e.g. "a-2b", "v-1.7").</param>
    /// <param name="mergedGap">The distance between neighbouring pages in a merged SVG, in points.</param>
    /// <returns>A <see cref="TypstDocument"/> that must be disposed to release the native memory.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown if <paramref name="mergedGap"/> is negative, infinite or NaN.</exception>
    /// <exception cref="InvalidOperationException">Thrown if the compilation fails, with the error message from Typst.</exception>
    /// <remarks>
    /// The returned document is independent of this compiler and stays valid after the compiler has
    /// been disposed.
    /// </remarks>
    public unsafe TypstDocument CompileToDocument(string format = "pdf", float ppi = 144.0f, IEnumerable<string>? pdfStandards = null, float mergedGap = 0f)
    {
        EnterExclusiveUse();
        try
        {
            if (!float.IsFinite(mergedGap) || mergedGap < 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(mergedGap), mergedGap, "The gap between merged SVG pages must be a finite, non-negative number of points.");
            }

            IntPtr formatPtr = Marshal.StringToCoTaskMemUTF8(format);
            string standardsStr = pdfStandards != null ? string.Join(",", pdfStandards) : "";
            IntPtr standardsPtr = Marshal.StringToCoTaskMemUTF8(standardsStr);

            try
            {
                var native = CsBindgen.NativeMethods.compile(_compiler, (byte*)formatPtr, ppi, mergedGap, (byte*)standardsPtr);

                // The P/Invoke is a preemptive-mode transition, so a collection can run while Typst is
                // compiling. `this` is dead from the field load above onwards, so without this the
                // finalizer could free the native world underneath the call that is still using it.
                GC.KeepAlive(this);

                try
                {
                    if (native.error_ptr != null)
                    {
                        var error = System.Text.Encoding.UTF8.GetString(new ReadOnlySpan<byte>(native.error_ptr, checked((int)native.error_len)));
                        throw new InvalidOperationException(error);
                    }

                    // From here on the document owns the native result and frees it when disposed.
                    return new TypstDocument(native);
                }
                catch
                {
                    CsBindgen.NativeMethods.free_compile_result(native);
                    throw;
                }
                finally
                {
                    // Trims the incremental compilation cache to what the last MaxCacheAge compilations
                    // used; EvictCache releases more. Independent of who owns the buffers.
                    CsBindgen.NativeMethods.reset_world();
                }
            }
            finally
            {
                if (formatPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(formatPtr);
                if (standardsPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(standardsPtr);
            }
        }
        finally
        {
            ExitExclusiveUse();
        }
    }

    /// <summary>
    /// Compiles the Typst document and copies the rendered output onto the managed heap.
    /// </summary>
    /// <returns>A <see cref="CompileOutcome"/> containing the compiled document buffers and any warnings.</returns>
    /// <exception cref="InvalidOperationException">Thrown if the compilation fails, with the error message from Typst.</exception>
    public CompileOutcome Compile(string format = "pdf", float ppi = 144.0f, IEnumerable<string>? pdfStandards = null)
    {
        using var document = CompileToDocument(format, ppi, pdfStandards);

        var managedBuffers = new List<byte[]>(document.OutputCount);
        for (int i = 0; i < document.OutputCount; i++)
        {
            managedBuffers.Add(document.GetOutputBytes(i));
        }

        return new CompileOutcome(managedBuffers, document.Warnings);
    }

    /// <summary>
    /// Compiles the Typst document directly to a PDF.
    /// </summary>
    /// <param name="pdfStandards">Optional PDF standards (e.g. "a-2b", "v-1.7").</param>
    /// <returns>A <see cref="PdfResult"/> containing the PDF bytes and any warnings.</returns>
    public PdfResult CompilePdf(IEnumerable<string>? pdfStandards = null)
    {
        var outcome = Compile(format: "pdf", pdfStandards: pdfStandards);
        return outcome.AsPdf();
    }

    /// <summary>
    /// Compiles the Typst document to a PDF and streams it straight to a file, without
    /// buffering it on the managed heap.
    /// </summary>
    /// <param name="outputFile">The path of the destination PDF file.</param>
    /// <param name="pdfStandards">Optional PDF standards (e.g. "a-2b", "v-1.7").</param>
    /// <returns>The warnings reported by the Typst compiler.</returns>
    public IReadOnlyList<string> CompilePdf(string outputFile, IEnumerable<string>? pdfStandards = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(outputFile);

        using var document = CompileToDocument("pdf", pdfStandards: pdfStandards);
        document.WriteOutputToFile(outputFile);
        return document.Warnings;
    }

    /// <summary>
    /// Asynchronously compiles the Typst document to a PDF and streams it straight to a file,
    /// without buffering it on the managed heap.
    /// </summary>
    /// <param name="outputFile">The path of the destination PDF file.</param>
    /// <param name="pdfStandards">Optional PDF standards (e.g. "a-2b", "v-1.7").</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The warnings reported by the Typst compiler.</returns>
    public async Task<IReadOnlyList<string>> CompilePdfAsync(string outputFile, IEnumerable<string>? pdfStandards = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(outputFile);

        using var document = CompileToDocument("pdf", pdfStandards: pdfStandards);
        await document.WriteOutputToFileAsync(outputFile, cancellationToken: cancellationToken).ConfigureAwait(false);
        return document.Warnings;
    }

    /// <summary>
    /// Compiles the Typst document to a PDF and writes it to a stream, without buffering it on
    /// the managed heap.
    /// </summary>
    /// <param name="destination">The destination stream to write the PDF bytes to.</param>
    /// <param name="pdfStandards">Optional PDF standards (e.g. "a-2b", "v-1.7").</param>
    /// <returns>The warnings reported by the Typst compiler.</returns>
    public IReadOnlyList<string> CompilePdf(Stream destination, IEnumerable<string>? pdfStandards = null)
    {
        ArgumentNullException.ThrowIfNull(destination);

        using var document = CompileToDocument("pdf", pdfStandards: pdfStandards);
        document.CopyOutputTo(destination);
        return document.Warnings;
    }

    /// <summary>
    /// Asynchronously compiles the Typst document to a PDF and writes it to a stream, without
    /// buffering it on the managed heap.
    /// </summary>
    /// <param name="destination">The destination stream to write the PDF bytes to.</param>
    /// <param name="pdfStandards">Optional PDF standards (e.g. "a-2b", "v-1.7").</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The warnings reported by the Typst compiler.</returns>
    public async Task<IReadOnlyList<string>> CompilePdfAsync(Stream destination, IEnumerable<string>? pdfStandards = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(destination);

        using var document = CompileToDocument("pdf", pdfStandards: pdfStandards);
        await document.CopyOutputToAsync(destination, cancellationToken: cancellationToken).ConfigureAwait(false);
        return document.Warnings;
    }

    /// <summary>
    /// Compiles the Typst document to SVG string pages (one per page).
    /// </summary>
    /// <param name="ppi">The pixels per inch for raster assets in the SVG.</param>
    /// <returns>A <see cref="SvgResult"/> containing SVG string per page and any warnings.</returns>
    public SvgResult CompileSvg(float ppi = 144.0f)
    {
        using var document = CompileToDocument(format: "svg", ppi: ppi);

        var pages = new List<string>(document.OutputCount);
        for (int i = 0; i < document.OutputCount; i++)
        {
            // Decoding straight from native memory skips the intermediate byte[] per page.
            pages.Add(System.Text.Encoding.UTF8.GetString(document.GetOutputSpan(i)));
        }

        return new SvgResult(pages, document.Warnings);
    }

    /// <summary>
    /// Compiles the Typst document to a single SVG holding every page, stacked top to bottom with
    /// <paramref name="gapInPoints"/> points between them. The image is as wide as the widest page.
    /// </summary>
    /// <param name="gapInPoints">The distance between neighbouring pages, in points.</param>
    /// <returns>A <see cref="SvgResult"/> containing the merged SVG as its only page, and any warnings.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown if <paramref name="gapInPoints"/> is negative, infinite or NaN.</exception>
    public SvgResult CompileMergedSvg(float gapInPoints = 0f)
    {
        using var document = CompileToDocument(format: "svg-merged", mergedGap: gapInPoints);
        var svg = System.Text.Encoding.UTF8.GetString(document.GetOutputSpan());
        return new SvgResult([svg], document.Warnings);
    }

    /// <summary>
    /// Compiles the Typst document to PNG image byte buffers (one per page).
    /// </summary>
    /// <param name="ppi">The pixels per inch resolution for the PNG export.</param>
    /// <returns>A <see cref="PngResult"/> containing PNG bytes per page and any warnings.</returns>
    public PngResult CompilePng(float ppi = 144.0f)
    {
        using var document = CompileToDocument(format: "png", ppi: ppi);

        var pages = new List<byte[]>(document.OutputCount);
        for (int i = 0; i < document.OutputCount; i++)
        {
            pages.Add(document.GetOutputBytes(i));
        }

        return new PngResult(pages, document.Warnings);
    }

    public record TypstWarning(string Message);

    /// <summary>
    /// Compiles the Typst document with the specified format and resolution.
    /// </summary>
    /// <param name="format">The output format (e.g., "pdf"). This parameter is currently not used by the underlying engine but is kept for future compatibility.</param>
    /// <param name="ppi">The pixels per inch for the output. This parameter is currently not used by the underlying engine but is kept for future compatibility.</param>
    /// <param name="pdfStandards">Optional PDF standard(s) to target (for example <c>"v-1.7"</c> or <c>"a-2b"</c>).</param>
    /// <returns>A tuple containing a list of byte arrays for each page and a list of warnings.</returns>
    public (List<byte[]> pages, List<TypstWarning> warnings) CompileToPages(string format = "pdf", float ppi = 144.0f, IEnumerable<string>? pdfStandards = null)
    {
        var outcome = Compile(format, ppi, pdfStandards);
        var pages = new List<byte[]>(outcome.Buffers);
        var warnings = outcome.Warnings
            .Select(message => new TypstWarning(message))
            .ToList();
        return (pages, warnings);
    }

    /// <summary>
    /// Compiles the Typst document and writes the output to one or more files.
    /// </summary>
    /// <param name="outputFile">The path for the output file. If the document has multiple pages, a page number will be appended to the file name for each page.</param>
    /// <param name="format">The output format: "pdf", "png", "svg", or "svg-merged" for a single SVG holding every page.</param>
    /// <param name="ppi">The pixels per inch used for raster output.</param>
    /// <param name="pdfStandards">Optional PDF standards (e.g. "a-2b", "v-1.7").</param>
    /// <param name="mergedGap">The distance between neighbouring pages in a merged SVG, in points.</param>
    public void Compile(string outputFile, string format, float ppi = 144.0f, IEnumerable<string>? pdfStandards = null, float mergedGap = 0f)
    {
        ArgumentException.ThrowIfNullOrEmpty(outputFile);

        using var document = CompileToDocument(format, ppi, pdfStandards, mergedGap);
        if (document.OutputCount == 1)
        {
            document.WriteOutputToFile(outputFile);
            return;
        }

        // A format that renders one buffer per page gets a page number appended, so "out.png"
        // becomes "out-1.png", "out-2.png" and so on.
        var directory = Path.GetDirectoryName(outputFile) ?? "";
        var fileName = Path.GetFileNameWithoutExtension(outputFile);
        var extension = Path.GetExtension(outputFile);

        for (int i = 0; i < document.OutputCount; i++)
        {
            document.WriteOutputToFile(Path.Combine(directory, $"{fileName}-{i + 1}{extension}"), i);
        }
    }

    /// <summary>
    /// Replaces the in-memory Typst source of the main document, updating its syntax tree in place
    /// so Typst preserves its file identity and incrementally re-parses only the changed range.
    /// </summary>
    /// <param name="source">The new Typst source code.</param>
    /// <exception cref="ArgumentNullException">Thrown if <paramref name="source"/> is null.</exception>
    /// <exception cref="ObjectDisposedException">Thrown if the compiler has been disposed.</exception>
    /// <exception cref="InvalidOperationException">Thrown if the compiler is already in use on another thread or if updating the source fails.</exception>
    public unsafe void SetSource(string source)
    {
        ArgumentNullException.ThrowIfNull(source);
        EnterExclusiveUse();
        try
        {
            int byteCount = Encoding.UTF8.GetByteCount(source);
            IntPtr sourcePtr = Marshal.AllocCoTaskMem(byteCount == 0 ? 1 : byteCount);
            try
            {
                int written = 0;
                if (byteCount > 0)
                {
                    fixed (char* chars = source)
                    {
                        written = Encoding.UTF8.GetBytes(chars, source.Length, (byte*)sourcePtr, byteCount);
                    }
                }

                var ok = CsBindgen.NativeMethods.set_source(_compiler, (byte*)sourcePtr, (nuint)written);
                GC.KeepAlive(this);

                if (!ok)
                {
                    throw new InvalidOperationException("Failed to set Typst source.");
                }
            }
            finally
            {
                Marshal.FreeCoTaskMem(sourcePtr);
            }
        }
        finally
        {
            ExitExclusiveUse();
        }
    }

    /// <summary>
    /// Sets the system inputs for the Typst compiler, which are accessible within the Typst script via `sys.inputs`.
    /// </summary>
    /// <param name="inputs">A dictionary of key-value pairs. Values are serialized to JSON and passed to the compiler.</param>
    /// <exception cref="Exception">Thrown if the inputs fail to be set in the native compiler.</exception>
    public void SetSysInputs(IDictionary<string, string> inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        var sysInputsJson = JsonSerializer.Serialize<IDictionary<string, string>>(inputs, sourceGenOptions);
        SetSysInputsJson(sysInputsJson);
    }

    /// <summary>
    /// Serializes <paramref name="inputs"/> as a JSON object using the provided source-generated
    /// <see cref="JsonTypeInfo{T}"/> and sets it as `sys.inputs` in the Typst compiler.
    /// Nested objects, arrays, numbers, booleans, and strings become native Typst dictionaries,
    /// arrays, numbers, booleans, and strings in `sys.inputs`.
    /// </summary>
    /// <typeparam name="T">The type of the inputs object (must serialize to a JSON object).</typeparam>
    /// <param name="inputs">The value to serialize as a JSON object.</param>
    /// <param name="jsonTypeInfo">The source-generated <see cref="JsonTypeInfo{T}"/> metadata.</param>
    public void SetSysInputs<T>(T inputs, JsonTypeInfo<T> jsonTypeInfo)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(jsonTypeInfo);
        var sysInputsJson = JsonSerializer.Serialize(inputs, jsonTypeInfo);
        SetSysInputsJson(sysInputsJson);
    }

    /// <summary>
    /// Sets `sys.inputs` in the Typst compiler from a raw JSON object string (e.g. <c>{"items": [1, 2, 3]}</c>).
    /// Nested JSON objects, arrays, numbers, booleans, and strings are deserialized directly into
    /// native Typst dictionaries, arrays, numbers, booleans, and strings in `sys.inputs`.
    /// </summary>
    /// <param name="json">A JSON object string.</param>
    /// <exception cref="ArgumentNullException">Thrown if <paramref name="json"/> is null.</exception>
    /// <exception cref="InvalidOperationException">Thrown if <paramref name="json"/> is not a valid JSON object or the compiler is in use on another thread.</exception>
    public unsafe void SetSysInputsJson(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        EnterExclusiveUse();
        try
        {
            var sysInputsPtr = Marshal.StringToCoTaskMemUTF8(json);
            try
            {
                var ok = CsBindgen.NativeMethods.set_sys_inputs(_compiler, (byte*)sysInputsPtr);
                GC.KeepAlive(this);

                if (!ok)
                {
                    throw new InvalidOperationException("Failed to set system inputs. Ensure the input is a valid JSON object.");
                }
            }
            finally
            {
                Marshal.FreeCoTaskMem(sysInputsPtr);
            }
        }
        finally
        {
            ExitExclusiveUse();
        }
    }


    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual unsafe void Dispose(bool disposing)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        if (disposing)
        {
            if (Interlocked.CompareExchange(ref _inUse, 1, 0) != 0)
            {
                throw new InvalidOperationException(
                    "Cannot dispose TypstCompiler while a compilation or operation is in progress on another thread.");
            }
        }

        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            if (disposing)
            {
                ExitExclusiveUse();
            }
            return;
        }

        if (_compiler != null)
        {
            CsBindgen.NativeMethods.free_compiler(_compiler);
            _compiler = null;
        }

        if (disposing)
        {
            ExitExclusiveUse();
        }
    }

    ~TypstCompiler()
    {
        Dispose(false);
    }

    private void EnterExclusiveUse()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        if (Interlocked.CompareExchange(ref _inUse, 1, 0) != 0)
        {
            throw new InvalidOperationException(
                "TypstCompiler is not thread-safe and is already in use on another thread. " +
                "Use TypstCompilerPool for concurrent compilations, or synchronize access to this instance.");
        }

        if (Volatile.Read(ref _disposed) != 0)
        {
            ExitExclusiveUse();
            throw new ObjectDisposedException(nameof(TypstCompiler));
        }
    }

    private void ExitExclusiveUse()
    {
        Volatile.Write(ref _inUse, 0);
    }
}

#pragma warning disable CS0618
public sealed record CompileOutcome(
    [property: Obsolete("Buffers is deprecated and will be removed in a future version. For PDF export, prefer 'compiler.CompilePdf()' or 'outcome.AsPdf()'. For SVG/PNG, prefer 'compiler.CompileSvg()' or 'compiler.CompilePng()'.")]
    IReadOnlyList<byte[]> Buffers, 
    IReadOnlyList<string> Warnings)
{
    /// <summary>
    /// Returns the primary buffer as a <see cref="PdfResult"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">Thrown if no buffers were produced.</exception>
    public PdfResult AsPdf()
    {
        if (Buffers.Count == 0)
        {
            throw new InvalidOperationException("No buffers were produced during compilation.");
        }
        return new PdfResult(Buffers[0], Warnings);
    }

    /// <summary>
    /// Gets the primary document buffer.
    /// </summary>
    public byte[] PrimaryBuffer => Buffers.Count > 0
        ? Buffers[0]
        : throw new InvalidOperationException("No buffers were produced during compilation.");
}
#pragma warning restore CS0618

/// <summary>
/// Represents the result of compiling a document to PDF format.
/// Supports implicit conversion to <c>byte[]</c>, <see cref="ReadOnlySpan{T}"/>, and <see cref="ReadOnlyMemory{T}"/>.
/// </summary>
public sealed record PdfResult(byte[] Bytes, IReadOnlyList<string> Warnings)
{
    /// <summary>
    /// Gets the length of the PDF byte buffer.
    /// </summary>
    public int Length => Bytes.Length;

    public static implicit operator byte[](PdfResult result) => result.Bytes;
    public static implicit operator ReadOnlySpan<byte>(PdfResult result) => result.Bytes;
    public static implicit operator ReadOnlyMemory<byte>(PdfResult result) => result.Bytes;

    /// <summary>
    /// Creates a readable <see cref="MemoryStream"/> over the PDF bytes.
    /// </summary>
    public MemoryStream ToStream() => new(Bytes);

    /// <summary>
    /// Saves the PDF bytes to a file.
    /// </summary>
    /// <param name="path">Destination file path.</param>
    public void Save(string path) => File.WriteAllBytes(path, Bytes);

    /// <summary>
    /// Saves the PDF bytes to a file asynchronously.
    /// </summary>
    /// <param name="path">Destination file path.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task SaveAsync(string path, CancellationToken cancellationToken = default) =>
        File.WriteAllBytesAsync(path, Bytes, cancellationToken);
}

/// <summary>
/// Walks the pages of a compile result without allocating.
/// </summary>
/// <remarks>
/// <see cref="SvgResult"/> and <see cref="PngResult"/> hold their pages behind
/// <see cref="IReadOnlyList{T}"/>. Returning that list's own enumerator would box it, because the
/// list hands it back as an <see cref="IEnumerator{T}"/> rather than as its own struct. Indexing
/// instead costs one interface call per page and nothing on the heap.
/// <para>
/// Both the <c>foreach</c> path and the interface path go through this type, so they agree. The
/// trade is that neither detects a page list mutated while it is being walked, which a
/// <see cref="List{T}"/> enumerator would have reported on the interface path alone. A compile
/// result is not something a caller is expected to mutate.
/// </para>
/// </remarks>
/// <typeparam name="T">The page type: an SVG string or the bytes of a PNG.</typeparam>
public struct PageEnumerator<T> : IEnumerator<T>
{
    private readonly IReadOnlyList<T> _pages;
    private readonly int _count;
    private int _index;

    internal PageEnumerator(IReadOnlyList<T> pages)
    {
        _pages = pages;
        _count = pages.Count;
        _index = -1;
    }

    public readonly T Current => _pages[_index];

    /// <summary>
    /// The boxed accessor is the one hand-written enumerator code reaches for, so it holds to the
    /// documented contract and reports an index outside the enumeration as
    /// <see cref="InvalidOperationException"/> rather than letting the list decide.
    /// </summary>
    readonly object? System.Collections.IEnumerator.Current => (uint)_index < (uint)_count
        ? Current
        : throw new InvalidOperationException("Enumeration has either not started or has already finished.");

    /// <summary>
    /// The index stops at the end rather than running on, so that repeated calls on an exhausted
    /// enumerator cannot eventually overflow it back into range.
    /// </summary>
    public bool MoveNext()
    {
        int next = _index + 1;
        if (next >= _count)
        {
            _index = _count;
            return false;
        }

        _index = next;
        return true;
    }

    public void Reset() => _index = -1;

    public readonly void Dispose()
    {
    }
}

/// <summary>
/// Represents the result of compiling a document to SVG format: one SVG string per page, or a
/// single one holding every page for a merged SVG.
/// Supports implicit conversion to <see cref="string"/> (returning the primary page SVG).
/// </summary>
public sealed record SvgResult(IReadOnlyList<string> Pages, IReadOnlyList<string> Warnings) : IReadOnlyList<string>
{
    public int Count => Pages.Count;
    public string this[int index] => Pages[index];

    /// <summary>
    /// Returns a struct enumerator, which <c>foreach</c> binds to in preference to the interface.
    /// Forwarding straight to <c>Pages.GetEnumerator()</c> would hand back the underlying list's
    /// enumerator through <see cref="IEnumerator{T}"/> and box it once per enumeration.
    /// </summary>
    public PageEnumerator<string> GetEnumerator() => new(Pages);

    IEnumerator<string> IEnumerable<string>.GetEnumerator() => new PageEnumerator<string>(Pages);
    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => new PageEnumerator<string>(Pages);

    /// <summary>
    /// Implicitly converts the <see cref="SvgResult"/> to a <see cref="string"/> containing the primary SVG page.
    /// </summary>
    public static implicit operator string(SvgResult result) => result.Pages.Count > 0 ? result.Pages[0] : string.Empty;

    /// <summary>
    /// Gets the single SVG page if exactly one page was generated.
    /// </summary>
    /// <exception cref="InvalidOperationException">Thrown if the document does not contain exactly 1 page.</exception>
    public string SinglePage => Pages.Count == 1 
        ? Pages[0] 
        : throw new InvalidOperationException($"Expected exactly 1 SVG page, but document produced {Pages.Count} pages.");

    /// <summary>
    /// Gets the primary (first) SVG page.
    /// </summary>
    /// <exception cref="InvalidOperationException">Thrown if no pages were produced.</exception>
    public string PrimaryPage => Pages.Count > 0
        ? Pages[0]
        : throw new InvalidOperationException("No SVG pages were produced during compilation.");

    /// <summary>
    /// Saves the primary SVG page (or specified page index) to a file.
    /// </summary>
    /// <param name="path">Destination file path.</param>
    /// <param name="pageIndex">Zero-based page index (defaults to 0).</param>
    public void Save(string path, int pageIndex = 0)
    {
        if (pageIndex < 0 || pageIndex >= Pages.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(pageIndex), $"Page index {pageIndex} is out of range for document with {Pages.Count} pages.");
        }
        File.WriteAllText(path, Pages[pageIndex]);
    }

    /// <summary>
    /// Saves the primary SVG page (or specified page index) to a file asynchronously.
    /// </summary>
    /// <param name="path">Destination file path.</param>
    /// <param name="pageIndex">Zero-based page index (defaults to 0).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task SaveAsync(string path, int pageIndex = 0, CancellationToken cancellationToken = default)
    {
        if (pageIndex < 0 || pageIndex >= Pages.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(pageIndex), $"Page index {pageIndex} is out of range for document with {Pages.Count} pages.");
        }
        return File.WriteAllTextAsync(path, Pages[pageIndex], cancellationToken);
    }
}

/// <summary>
/// Represents the result of compiling a document to PNG format (one PNG image byte array per page).
/// Supports implicit conversion to <c>byte[]</c> (returning the primary page PNG bytes).
/// </summary>
public sealed record PngResult(IReadOnlyList<byte[]> Pages, IReadOnlyList<string> Warnings) : IReadOnlyList<byte[]>
{
    public int Count => Pages.Count;
    public byte[] this[int index] => Pages[index];

    /// <summary>
    /// Returns a struct enumerator, which <c>foreach</c> binds to in preference to the interface.
    /// Forwarding straight to <c>Pages.GetEnumerator()</c> would hand back the underlying list's
    /// enumerator through <see cref="IEnumerator{T}"/> and box it once per enumeration.
    /// </summary>
    public PageEnumerator<byte[]> GetEnumerator() => new(Pages);

    IEnumerator<byte[]> IEnumerable<byte[]>.GetEnumerator() => new PageEnumerator<byte[]>(Pages);
    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => new PageEnumerator<byte[]>(Pages);

    /// <summary>
    /// Implicitly converts the <see cref="PngResult"/> to <c>byte[]</c> of the primary PNG page.
    /// </summary>
    public static implicit operator byte[](PngResult result) => result.Pages.Count > 0 ? result.Pages[0] : [];

    /// <summary>
    /// Gets the single PNG page bytes if exactly one page was generated.
    /// </summary>
    /// <exception cref="InvalidOperationException">Thrown if the document does not contain exactly 1 page.</exception>
    public byte[] SinglePage => Pages.Count == 1
        ? Pages[0]
        : throw new InvalidOperationException($"Expected exactly 1 PNG page, but document produced {Pages.Count} pages.");

    /// <summary>
    /// Gets the primary (first) PNG page bytes.
    /// </summary>
    /// <exception cref="InvalidOperationException">Thrown if no pages were produced.</exception>
    public byte[] PrimaryPage => Pages.Count > 0
        ? Pages[0]
        : throw new InvalidOperationException("No PNG pages were produced during compilation.");

    /// <summary>
    /// Saves the primary PNG page (or specified page index) to a file.
    /// </summary>
    /// <param name="path">Destination file path.</param>
    /// <param name="pageIndex">Zero-based page index (defaults to 0).</param>
    public void Save(string path, int pageIndex = 0)
    {
        if (pageIndex < 0 || pageIndex >= Pages.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(pageIndex), $"Page index {pageIndex} is out of range for document with {Pages.Count} pages.");
        }
        File.WriteAllBytes(path, Pages[pageIndex]);
    }

    /// <summary>
    /// Saves the primary PNG page (or specified page index) to a file asynchronously.
    /// </summary>
    /// <param name="path">Destination file path.</param>
    /// <param name="pageIndex">Zero-based page index (defaults to 0).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task SaveAsync(string path, int pageIndex = 0, CancellationToken cancellationToken = default)
    {
        if (pageIndex < 0 || pageIndex >= Pages.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(pageIndex), $"Page index {pageIndex} is out of range for document with {Pages.Count} pages.");
        }
        return File.WriteAllBytesAsync(path, Pages[pageIndex], cancellationToken);
    }
}

public sealed record AllocationSnapshot(ulong BufferCount, ulong BufferBytes, ulong WarningCount, ulong WarningBytes);
