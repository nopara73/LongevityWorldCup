using System.IO.Compression;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Webp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;

namespace LongevityWorldCup.Tests;

public sealed partial class MediaKitBrowserTests
{
    // Previews wait until released, so the sheet is measured before any picture arrives.
    private const string HeldPreviews = """
        const resize = window.createImageBitmap.bind(window);
        const previews = new Promise(resolve => window.releasePreviews = resolve);
        window.createImageBitmap = async (...args) => { await previews; return resize(...args); };
        """;

    // Each well against its file's shape, and each folder's rows: one picture height per row,
    // and every row but the last spanning the folder. On phones, photo folders are even
    // columns of whole pictures, and each logo sits whole in a wide 2:1 well of its own.
    private const string SheetProblems = """
        shapes => {
            const issues = [];
            for (const image of document.querySelectorAll('#fileList .media-file-thumb img')) {
                const well = image.parentElement.getBoundingClientRect();
                const phoneLogo = innerWidth <= 600 && image.closest('.media-kit-logos');
                if (phoneLogo && getComputedStyle(image).objectFit !== 'contain') issues.push(`${image.dataset.path}: a logo cropped by its well`);
                const expected = phoneLogo ? 2 : shapes[image.dataset.path];
                // A very wide mark alone on a narrow row keeps the well deep enough for its download control.
                const floored = well.height <= parseFloat(getComputedStyle(image.parentElement).minHeight) + 0.5 && well.width / well.height < expected;
                if (!floored && !(Math.abs(well.width / well.height / expected - 1) < 0.015))
                    issues.push(`${image.dataset.path}: a ${(well.width / well.height).toFixed(3)} well for a ${expected.toFixed(3)} picture`);
                if (getComputedStyle(image.parentElement, '::before').content !== 'none')
                    issues.push(`${image.dataset.path}: a backdrop around the picture`);
            }
            for (const list of document.querySelectorAll('#fileList .media-kit-tiles:not(.media-kit-docs)')) {
                const box = list.getBoundingClientRect();
                if (getComputedStyle(list).columnCount !== 'auto') {
                    const widths = [...list.children].map(tile => tile.getBoundingClientRect().width);
                    if (Math.max(...widths) - Math.min(...widths) > 1) issues.push(`${list.parentElement.querySelector('.media-kit-group-title')?.textContent}: uneven columns`);
                    for (const tile of list.children) {
                        const t = tile.getBoundingClientRect();
                        if (t.left < box.left - 1 || t.right > box.right + 1) issues.push(`${tile.querySelector('.media-file-name').textContent}: outside the folder`);
                    }
                    continue;
                }
                const rows = new Map();
                for (const tile of list.children) {
                    const top = Math.round(tile.getBoundingClientRect().top);
                    rows.set(top, [...(rows.get(top) || []), tile]);
                }
                [...rows.values()].forEach((row, index, all) => {
                    const names = row.map(tile => tile.querySelector('.media-file-name').textContent).join(', ');
                    const heights = row.map(tile => tile.querySelector('.media-file-thumb').getBoundingClientRect().height);
                    if (Math.max(...heights) - Math.min(...heights) > 1) issues.push(`${names}: pictures ${heights.map(Math.round).join('/')}px tall`);
                    const left = Math.min(...row.map(tile => tile.getBoundingClientRect().left));
                    const right = Math.max(...row.map(tile => tile.getBoundingClientRect().right));
                    if (Math.abs(left - box.left) > 1 || right > box.right + 1) issues.push(`${names}: outside the folder`);
                    if (index < all.length - 1 && box.right - right > 1) issues.push(`${names}: a row ${Math.round(box.right - right)}px short`);
                });
            }
            if (document.documentElement.scrollWidth > innerWidth + 1) issues.push('the page scrolls sideways');
            return issues;
        }
        """;

    private const string WellPositions = """
        () => [...document.querySelectorAll('#fileList .media-file-thumb')].map(well => {
            const box = well.getBoundingClientRect();
            return [box.left, box.top + scrollY, box.width, box.height].map(value => Math.round(value * 2) / 2).join(' ');
        })
        """;

    [Fact]
    public async Task PhoneFolders_KeepWholeNamesAndFullWidthLogosAsTextAndWidthChange()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 600, Height = 320 }, ReducedMotion = ReducedMotion.Reduce
        });
        var archive = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await context.RouteAsync("**/MediaKit.zip*", async route => { await archive.Task; await route.FallbackAsync(); });
        var page = await context.NewPageAsync();
        var response = page.WaitForResponseAsync(r => new Uri(r.Url).AbsolutePath == "/assets/media-kit/MediaKit.zip");
        int loadingTop;
        try
        {
            await page.GotoAsync("/media");
            await page.EvaluateAsync("() => document.fonts.ready");
            loadingTop = await page.Locator("#zipPreview").EvaluateAsync<int>("e => e.offsetTop");
        }
        finally { archive.SetResult(); }
        Assert.Null(await (await response).FinishedAsync());
        await Assertions.Expect(page.Locator(".media-kit-logos")).ToBeVisibleAsync();
        var problems = await page.EvaluateAsync<string[]>("""
            top => {
                const issues = [];
                if (Math.abs(document.querySelector('#zipPreview').offsetTop - top) > 1) issues.push('cover jumped');
                const photos = document.querySelector('.media-kit-tiles:not(.media-kit-docs, .media-kit-featured, .media-kit-logos)');
                const columns = new Set([...photos.children].map(t => Math.round(t.getBoundingClientRect().left)));
                if (columns.size !== 2) issues.push('expected two photo columns');
                if ([...photos.children].some(t => t.style.flex)) issues.push('sized phone columns as desktop rows');
                const logos = document.querySelector('.media-kit-logos');
                if ([...logos.children].some(t => Math.abs(t.offsetWidth - logos.clientWidth) > 1)) issues.push('short logo card');
                return issues;
            }
            """, loadingTop);
        await page.SetViewportSizeAsync(320, 568);
        await page.EvaluateAsync("document.documentElement.style.fontSize = '200%'");
        var clipped = await page.EvaluateAsync<string[]>("""
            async () => {
                await document.fonts.ready;
                await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
                const issues = [];
                for (const name of document.querySelectorAll('.media-file-name')) {
                    if ([name, ...name.children].some(e => e.scrollWidth > e.clientWidth + 1 || e.scrollHeight > e.clientHeight + 1))
                        issues.push(name.textContent);
                }
                const heading = document.querySelector('.media-kit-group-title');
                if (heading.offsetHeight > parseFloat(getComputedStyle(heading).lineHeight) + 1) issues.push('split folder name');
                return issues;
            }
            """);
        Assert.Empty(problems.Concat(clipped));
    }

    [Theory]
    [InlineData(1440, 900, false, 100)]
    [InlineData(768, 1024, true, 100)]
    [InlineData(390, 844, true, 100)]
    [InlineData(390, 844, false, 200)]
    public async Task PictureRows_ShowEveryPictureWholeAtItsOwnShapeBeforeItsPreviewArrives(int width, int height, bool dark, int textSize)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = height },
            ColorScheme = dark ? ColorScheme.Dark : ColorScheme.Light,
            ReducedMotion = ReducedMotion.Reduce,
            IsMobile = width < 600,
            HasTouch = width < 600
        });
        var files = ShapedKitFiles();
        var shapes = PictureShapes(files);
        await InstallKitFixtureAsync(context, kitFiles: files);
        await context.AddInitScriptAsync(HeldPreviews);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/media", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Assertions.Expect(page.Locator(".media-kit-main .media-file-row")).ToHaveCountAsync(files.Count);
        await page.EvaluateAsync("size => document.documentElement.style.fontSize = size + '%'", textSize);
        await page.EvaluateAsync("async () => { await document.fonts.ready; await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve))); }");
        await Assertions.Expect(page.Locator(".media-file-thumb[data-state='loading']")).ToHaveCountAsync(shapes.Count);

        var problems = await page.EvaluateAsync<string[]>(SheetProblems, shapes);
        Assert.True(problems.Length == 0, $"{width}x{height} at {textSize}% before previews: {string.Join("; ", problems.Take(6))}");
        var wells = await page.EvaluateAsync<string[]>(WellPositions);

        await page.EvaluateAsync("window.releasePreviews()");
        foreach (var image in await page.Locator("#fileList .media-file-thumb img").AllAsync())
        {
            await image.ScrollIntoViewIfNeededAsync();
            await Assertions.Expect(image.Locator("..")).ToHaveAttributeAsync("data-state", "ready");
        }
        await page.EvaluateAsync("async () => { await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve))); }");
        Assert.Equal(wells, await page.EvaluateAsync<string[]>(WellPositions));
        var shown = await page.EvaluateAsync<string[]>("""
            () => [...document.querySelectorAll('#fileList .media-file-thumb img')]
                // Phone logos sit whole in their 2:1 wells; SheetProblems checks they are contained.
                .filter(image => !(innerWidth <= 600 && image.closest('.media-kit-logos')))
                .filter(image => Math.abs(image.naturalWidth / image.naturalHeight / (image.clientWidth / image.clientHeight) - 1) > 0.02)
                .map(image => image.dataset.path)
            """);
        Assert.True(shown.Length == 0, $"Previews do not fill their wells: {string.Join(", ", shown)}");
    }

    [Fact]
    public async Task PictureRows_ReadTheDeployedKitsShapesFromItsArchive()
    {
        var environment = App.Services.GetRequiredService<IWebHostEnvironment>();
        var source = Path.GetFullPath(Path.Combine(environment.ContentRootPath, "..", "LongevityWorldCup.Documentation", "MediaKit.zip"));
        var shapes = new Dictionary<string, double>();
        using (var archive = ZipFile.OpenRead(source))
        {
            foreach (var entry in archive.Entries.Where(entry => Path.GetExtension(entry.Name).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".webp"))
            {
                await using var stream = entry.Open();
                var info = await Image.IdentifyAsync(stream);
                shapes[entry.FullName] = (double)info.Width / info.Height;
            }
        }
        Assert.NotEmpty(shapes);

        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        await context.AddInitScriptAsync(HeldPreviews);
        var page = await context.NewPageAsync();
        // The archive starts after DOMContentLoaded. Its transfer can outlast page load.
        var archiveResponse = page.WaitForResponseAsync(response =>
            new Uri(response.Url).AbsolutePath == "/assets/media-kit/MediaKit.zip");
        await page.GotoAsync("/media");
        var response = await archiveResponse;
        Assert.True(response.Ok);
        Assert.Null(await response.FinishedAsync());
        await Assertions.Expect(page.Locator("#fileList .media-kit-group").First).ToBeVisibleAsync();
        var previewed = await page.Locator("#fileList .media-file-thumb img").EvaluateAllAsync<string[]>("images => images.map(image => image.dataset.path)");
        Assert.NotEmpty(previewed);
        var problems = await page.EvaluateAsync<string[]>(SheetProblems, previewed.ToDictionary(path => path, path => shapes[path]));
        Assert.True(problems.Length == 0, string.Join("; ", problems.Take(6)));

        // A height change outside the sheet must not remeasure every folder.
        Assert.Equal(0, await page.EvaluateAsync<int>("""
            async () => {
                const frame = () => new Promise(requestAnimationFrame);
                await document.fonts.ready;
                await frame(); await frame();
                let reads = 0;
                const width = Object.getOwnPropertyDescriptor(Element.prototype, 'clientWidth').get;
                for (const list of document.querySelectorAll('#fileList .media-kit-tiles')) {
                    Object.defineProperty(list, 'clientWidth', { get() { reads++; return width.call(this); } });
                }
                document.querySelector('.media-kit-contact').style.marginBottom = '110px';
                await frame(); await frame();
                return reads;
            }
            """));
    }

    private static Dictionary<string, double> PictureShapes(IReadOnlyDictionary<string, string> files) => files
        .Where(file => Path.GetExtension(file.Key).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".webp")
        .ToDictionary(file => file.Key, file =>
        {
            var info = Image.Identify(Convert.FromBase64String(file.Value));
            return (double)info.Width / info.Height;
        });

    // Folders of pictures in several shapes and encodings, as a press kit collects them.
    private static Dictionary<string, string> ShapedKitFiles()
    {
        var pictures = new (string Path, int Width, int Height, bool Transparent)[]
        {
            ("MediaKit/Hero.jpg", 1430, 1000, false),
            ("MediaKit/athletes/charlotte.webp", 900, 600, false),
            ("MediaKit/athletes/dave.jpg", 400, 560, false),
            ("MediaKit/athletes/erin.jpg", 1280, 720, false),
            ("MediaKit/athletes/larissa.png", 683, 500, false),
            ("MediaKit/athletes/philipp.webp", 360, 540, false),
            ("MediaKit/athletes/valerie.jpg", 450, 600, false),
            ("MediaKit/Logos/Cutout.png", 512, 512, true),
            ("MediaKit/Logos/Lossless.webp", 600, 400, true),
            ("MediaKit/Logos/Square.png", 640, 640, false),
            ("MediaKit/Team/Wide.png", 960, 540, false),
            ("MediaKit/Team/Group.jpg", 960, 540, false),
            ("MediaKit/Team/Stage.webp", 960, 540, false)
        };
        var files = new Dictionary<string, string>
        {
            ["MediaKit/README.txt"] = KitFiles.Value["MediaKit/README.txt"],
            ["MediaKit/Team/Bio.txt"] = KitFiles.Value["MediaKit/README.txt"]
        };
        foreach (var (path, width, height, transparent) in pictures)
        {
            using var image = new Image<Rgba32>(width, height, transparent ? new Rgba32(0, 0, 0, 0) : new Rgba32(0x12, 0x67, 0x47));
            image.ProcessPixelRows(accessor =>
            {
                for (var y = 0; y < accessor.Height; y++)
                    accessor.GetRowSpan(y)[..(width / 4)].Fill(new Rgba32(0xf0, 0xdf, 0xca));
            });
            using var stream = new MemoryStream();
            switch (Path.GetExtension(path))
            {
                case ".jpg": image.SaveAsJpeg(stream); break;
                case ".webp": image.SaveAsWebp(stream, new WebpEncoder { FileFormat = transparent ? WebpFileFormatType.Lossless : WebpFileFormatType.Lossy }); break;
                default: image.SaveAsPng(stream); break;
            }
            files[path] = Convert.ToBase64String(stream.ToArray());
        }
        return files;
    }
}
