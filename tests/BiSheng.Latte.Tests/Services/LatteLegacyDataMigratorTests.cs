using System.IO;
using BiSheng.Latte.Data;
using BiSheng.Editor.Clipboard;
using BiSheng.Latte.Services;
using BiSheng.Latte.Tests.Fixtures;

namespace BiSheng.Latte.Tests.Services;

/// <summary>exe ????? LocalAppData ?????</summary>
public sealed class LatteLegacyDataMigratorTests : IDisposable
{
    private readonly string _legacyRoot;
    private readonly string _appDataRoot;

    public LatteLegacyDataMigratorTests()
    {
        _legacyRoot = Path.Combine(Path.GetTempPath(), "bisheng-legacy-" + Guid.NewGuid().ToString("N"));
        _appDataRoot = Path.Combine(Path.GetTempPath(), "bisheng-appdata-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_legacyRoot);
        Directory.CreateDirectory(_appDataRoot);
        LatteAppPaths.RootOverrideForTests = _appDataRoot;
    }

    public void Dispose()
    {
        LatteAppPaths.RootOverrideForTests = null;
        TryDelete(_legacyRoot);
        TryDelete(_appDataRoot);
    }

    /// <summary>?? local.db?config.json?images ??????????</summary>
    [Fact]
    public void MigrateIfNeeded_CopiesLegacyDataAndRenamesSources()
    {
        File.WriteAllText(Path.Combine(_legacyRoot, "local.db"), "db-bytes");
        File.WriteAllText(Path.Combine(_legacyRoot, "config.json"), "{\"ServerUrl\":\"https://x\"}");
        var images = Path.Combine(_legacyRoot, "images");
        Directory.CreateDirectory(images);
        File.WriteAllBytes(Path.Combine(images, "a.png"), [1, 2, 3]);

        var result = LatteLegacyDataMigrator.MigrateIfNeeded(_legacyRoot);

        Assert.True(result.HadWork);
        Assert.Equal("db-bytes", File.ReadAllText(LatteAppPaths.DatabaseFile));
        Assert.Contains("https://x", File.ReadAllText(LatteAppPaths.ConfigFile));
        Assert.True(File.Exists(Path.Combine(LatteAppPaths.ImagesDirectory, "a.png")));
        Assert.True(File.Exists(Path.Combine(_legacyRoot, "local.db.bak-before-appdata")));
        Assert.True(File.Exists(Path.Combine(_legacyRoot, "config.json.bak-before-appdata")));
        Assert.True(Directory.Exists(images + ".bak-before-appdata"));
        Assert.False(File.Exists(Path.Combine(_legacyRoot, "local.db")));
    }

    /// <summary>???? local.db ??????????</summary>
    [Fact]
    public void MigrateIfNeeded_SkipsDatabaseWhenDestinationExists()
    {
        var legacyDb = Path.Combine(_legacyRoot, "local.db");
        File.WriteAllText(legacyDb, "old");
        File.WriteAllText(LatteAppPaths.DatabaseFile, "new");

        var result = LatteLegacyDataMigrator.MigrateIfNeeded(_legacyRoot);

        Assert.False(result.HadWork);
        Assert.Equal("new", File.ReadAllText(LatteAppPaths.DatabaseFile));
        Assert.True(File.Exists(legacyDb));
        Assert.Contains("local.db", result.Summary, StringComparison.Ordinal);
    }

    /// <summary>从文件管理器导入图片时，文件名、上传类型和离线读取路径都应匹配原始字节。</summary>
    [Theory]
    [InlineData(".JPG", "image/jpeg")]
    [InlineData(".gif", "image/gif")]
    [InlineData(".webp", "image/webp")]
    [InlineData(".png", "image/png")]
    public void ImportImageFile_PreservesFormatAndSource(string extension, string mime)
    {
        var source = Path.Combine(_legacyRoot, "原图" + extension);
        byte[] bytes = [1, 2, 3, 4];
        File.WriteAllBytes(source, bytes);
        var id = Guid.NewGuid();
        Directory.CreateDirectory(LatteAppPaths.ImagesDirectory);
        var target = Path.Combine(LatteAppPaths.ImagesDirectory, $"{id}.png");
        var path = ClipboardHelper.ImportImageFile(source, target);

        Assert.NotNull(path);
        Assert.Equal(extension.ToLowerInvariant(), Path.GetExtension(path));
        Assert.Equal(mime, ImageStorageService.GuessContentType(path));
        Assert.Equal(path, LatteAppPaths.FindImage(id.ToString()));
        Assert.Equal(bytes, File.ReadAllBytes(path));
        Assert.Equal(bytes, File.ReadAllBytes(source));
    }

    /// <summary>离线粘贴的图片迁移后应可显示并重新上传，缺失的文件不能误判为已恢复。</summary>
    [Fact]
    public void RepairMigratedPaths_RecoversOnlyMovedFilesAndPreservesLaterFailures()
    {
        using var database = new LatteTestDbFactory();
        var storage = new ImageStorageService(() => new LocalDbContext());
        var note = Guid.NewGuid();
        var recovered = Guid.NewGuid();
        var missing = Guid.NewGuid();
        var legacy = Directory.CreateDirectory(Path.Combine(_legacyRoot, "images"));
        var oldPath = Path.Combine(legacy.FullName, $"{recovered}.jpg");
        File.WriteAllBytes(oldPath, [1, 2, 3]);
        File.WriteAllBytes(Path.Combine(legacy.FullName, $"{missing}.png.tmp"), [4]);
        storage.RecordImage(recovered, note, oldPath);
        storage.RecordImage(missing, note, Path.Combine(legacy.FullName, $"{missing}.png"));
        for (int i = 0; i < 3; i++)
        {
            storage.MarkFailed(recovered);
            storage.MarkFailed(missing);
        }

        LatteLegacyDataMigrator.MigrateIfNeeded(_legacyRoot);
        storage.RepairMigratedPaths();
        var image = Assert.Single(storage.GetUnsyncedImages());
        Assert.Equal(recovered, image.Id);
        Assert.Equal(0, image.RetryCount);
        Assert.Equal(Path.Combine(LatteAppPaths.ImagesDirectory, $"{recovered}.jpg"), image.FilePath);
        Assert.Equal(image.FilePath, LatteAppPaths.FindImage(recovered.ToString("N")));
        Assert.Null(LatteAppPaths.FindImage(missing.ToString()));

        storage.MarkFailed(recovered);
        storage.RepairMigratedPaths();
        Assert.Equal(1, Assert.Single(storage.GetUnsyncedImages()).RetryCount);
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
            // ??????
        }
    }
}
