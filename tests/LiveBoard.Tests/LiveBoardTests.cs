using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LiveBoard.Models;
using LiveBoard.Services;
using LiveBoard.ViewModels;

namespace LiveBoard.Tests;

public sealed class LiveBoardTests : IDisposable
{
    private readonly string _tempRoot;

    public LiveBoardTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "LiveBoardTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
        }
        catch
        {
        }
    }

    [Fact]
    public void NaturalSort_MatchesWindowsExplorerOrder()
    {
        var names = new[]
        {
            "10.jpg",
            "2.jpg",
            "1.jpg",
            "02 - Flow.png",
            "10 - End.png",
            "01 - Intro.png",
            "slide_20.webp",
            "slide_3.webp"
        };

        var items = names
            .Select(n => new ImageItem(Path.Combine(_tempRoot, n), n, n, 100, DateTime.UtcNow))
            .ToList();

        items.Sort(ImageItemComparer.ByName);
        var sorted = items.Select(i => i.FileName).ToList();

        Assert.Equal(
            new[]
            {
                "01 - Intro.png",
                "1.jpg",
                "02 - Flow.png",
                "2.jpg",
                "10 - End.png",
                "10.jpg",
                "slide_3.webp",
                "slide_20.webp"
            },
            sorted);
    }

    [Fact]
    public void DateModifiedSort_OrdersOldestToNewest()
    {
        var t1 = new DateTime(2026, 1, 1, 10, 0, 0, DateTimeKind.Utc);
        var t2 = t1.AddSeconds(5);
        var t3 = t1.AddSeconds(10);

        var items = new List<ImageItem>
        {
            new("c.png", "c.png", "c.png", 10, t2),
            new("z.png", "z.png", "z.png", 10, t1),
            new("a.png", "a.png", "a.png", 10, t3),
        };

        items.Sort(ImageItemComparer.ByDateModified);
        Assert.Equal(new[] { "z.png", "c.png", "a.png" }, items.Select(i => i.FileName));
    }

    [Fact]
    public void FileFilter_IgnoresTempHiddenDotAndZeroByteFiles()
    {
        string dotRoot = Path.Combine(_tempRoot, ".hidden-parent-root");
        Directory.CreateDirectory(dotRoot);

        string validPng = WritePng(Path.Combine(dotRoot, "board.png"), 8, 8, Colors.CornflowerBlue);
        string validJpg = WriteJpeg(Path.Combine(dotRoot, "photo.JPG"), 8, 8, Colors.Orange);
        string validJpeg = WriteJpeg(Path.Combine(dotRoot, "alt.jpeg"), 8, 8, Colors.Green);
        string validWebp = WriteMinimalWebp(Path.Combine(dotRoot, "tiny.webp"));

        string dotFile = WritePng(Path.Combine(dotRoot, ".draft.png"), 4, 4, Colors.Red);
        string tmpFile = Path.Combine(dotRoot, "saving.tmp");
        File.WriteAllBytes(tmpFile, File.ReadAllBytes(validPng));
        string compoundTmp = Path.Combine(dotRoot, "slide.png.tmp");
        File.WriteAllBytes(compoundTmp, File.ReadAllBytes(validPng));
        string partFile = Path.Combine(dotRoot, "slide.jpg.part");
        File.WriteAllBytes(partFile, File.ReadAllBytes(validPng));
        string crDownload = Path.Combine(dotRoot, "slide.webp.crdownload");
        File.WriteAllBytes(crDownload, File.ReadAllBytes(validPng));
        string zeroByte = Path.Combine(dotRoot, "empty.png");
        File.WriteAllBytes(zeroByte, Array.Empty<byte>());
        string hiddenAttr = WritePng(Path.Combine(dotRoot, "hidden.png"), 4, 4, Colors.Black);
        File.SetAttributes(hiddenAttr, FileAttributes.Hidden);

        string dotSubDir = Path.Combine(dotRoot, ".cache");
        Directory.CreateDirectory(dotSubDir);
        string insideDotDir = WritePng(Path.Combine(dotSubDir, "thumb.png"), 4, 4, Colors.White);

        Assert.True(FileFilter.TryBuildImageItem(dotRoot, validPng, out _));
        Assert.True(FileFilter.TryBuildImageItem(dotRoot, validJpg, out _));
        Assert.True(FileFilter.TryBuildImageItem(dotRoot, validJpeg, out _));
        Assert.True(FileFilter.TryBuildImageItem(dotRoot, validWebp, out _));

        Assert.False(FileFilter.TryBuildImageItem(dotRoot, dotFile, out _));
        Assert.False(FileFilter.TryBuildImageItem(dotRoot, tmpFile, out _));
        Assert.False(FileFilter.TryBuildImageItem(dotRoot, compoundTmp, out _));
        Assert.False(FileFilter.TryBuildImageItem(dotRoot, partFile, out _));
        Assert.False(FileFilter.TryBuildImageItem(dotRoot, crDownload, out _));
        Assert.False(FileFilter.TryBuildImageItem(dotRoot, zeroByte, out _));
        Assert.False(FileFilter.TryBuildImageItem(dotRoot, hiddenAttr, out _));
        Assert.False(FileFilter.TryBuildImageItem(dotRoot, insideDotDir, out _));
    }

    [Fact]
    public async Task ImageLoader_LoadsWithoutLockingFile_PngJpgAndWebp()
    {
        var loader = new ImageLoaderService();
        string png = WritePng(Path.Combine(_tempRoot, "lock_test.png"), 32, 24, Colors.Teal);
        byte[] replacement = File.ReadAllBytes(png);
        string jpg = WriteJpeg(Path.Combine(_tempRoot, "lock_test.jpg"), 40, 20, Colors.Coral);
        string webp = WriteMinimalWebp(Path.Combine(_tempRoot, "lock_test.webp"));

        foreach (var (path, expectedW, expectedH) in new[] { (png, 32, 24), (jpg, 40, 20), (webp, 1, 1) })
        {
            var result = await loader.LoadFullImageAsync(path, CancellationToken.None);
            Assert.True(result.IsSuccess, $"Expected {Path.GetFileName(path)} to load, error={result.ErrorMessage}");
            Assert.NotNull(result.Image);
            Assert.True(result.Image!.IsFrozen);
            Assert.Equal(expectedW, result.PixelWidth);
            Assert.Equal(expectedH, result.PixelHeight);

            // Prove zero disk lock: open exclusively, overwrite, and delete immediately.
            using (var exclusive = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Assert.True(exclusive.Length > 0);
            }

            File.WriteAllBytes(path, replacement);
            File.Delete(path);
            Assert.False(File.Exists(path));
        }
    }

    [Fact]
    public async Task ImageLoader_RetriesUntilIncompleteFileFinishesWriting()
    {
        var loader = new ImageLoaderService();
        string tempPngSrc = WritePng(Path.Combine(_tempRoot, "src_complete.png"), 20, 16, Colors.MediumPurple);
        byte[] fullBytes = File.ReadAllBytes(tempPngSrc);
        string targetPath = Path.Combine(_tempRoot, "still_writing.png");

        // Write truncated PNG missing IEND.
        File.WriteAllBytes(targetPath, fullBytes[..(fullBytes.Length / 2)]);

        var loadTask = loader.LoadFullImageAsync(targetPath, CancellationToken.None, maxWaitMs: 3000);

        await Task.Delay(220);
        // Simulate writer completing flush into target path.
        using (var fs = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite))
        {
            fs.Write(fullBytes);
            fs.Flush();
        }

        var result = await loadTask;
        Assert.True(result.IsSuccess, result.ErrorMessage);
        Assert.Equal(20, result.PixelWidth);
        Assert.Equal(16, result.PixelHeight);
    }

    [Fact]
    public async Task FolderWatcher_DetectsAddModifyRenameDeleteAndSubfolders()
    {
        string watchDir = Path.Combine(_tempRoot, "watch");
        string subDir = Path.Combine(watchDir, "nested");
        Directory.CreateDirectory(subDir);

        var snapshots = new List<FolderSnapshotEventArgs>();
        var signal = new SemaphoreSlim(0);
        using var watcher = new FolderWatcherService(TimeSpan.FromMilliseconds(350));
        watcher.SnapshotUpdated += (_, e) =>
        {
            lock (snapshots) snapshots.Add(e);
            signal.Release();
        };

        watcher.StartWatching(watchDir, watchSubfolders: false, SortMode.Name);

        // Initial empty scan.
        var initial = await WaitForSnapshotAsync(snapshots, signal, s => s.Kind == FolderSnapshotKind.Initial);
        Assert.Empty(initial.Items);

        // Temp file and nested file (while WatchSubfolders is false) should be ignored.
        File.WriteAllBytes(Path.Combine(watchDir, "ignore.tmp"), new byte[] { 1, 2, 3 });
        WritePng(Path.Combine(subDir, "sub.png"), 10, 10, Colors.Gold);

        // Valid add.
        string file1 = WritePng(Path.Combine(watchDir, "01.png"), 10, 10, Colors.DodgerBlue);
        var added = await WaitForSnapshotAsync(snapshots, signal, s => s.Added.Any(a => a.FileName == "01.png"));
        Assert.Single(added.Items);

        // Modify.
        await Task.Delay(50);
        WritePng(file1, 16, 12, Colors.Crimson);
        await WaitForSnapshotAsync(snapshots, signal, s => s.Modified.Any(m => m.FileName == "01.png"));

        // Rename.
        string file1Renamed = Path.Combine(watchDir, "01_renamed.png");
        File.Move(file1, file1Renamed);
        var renamed = await WaitForSnapshotAsync(
            snapshots,
            signal,
            s => s.Items.Any(i => i.FileName == "01_renamed.png") && !s.Items.Any(i => i.FileName == "01.png"));
        Assert.Single(renamed.Items);
        Assert.Contains("01_renamed.png", renamed.Items[0].FileName);

        // Delete.
        File.Delete(file1Renamed);
        var deleted = await WaitForSnapshotAsync(snapshots, signal, s => s.Items.Count == 0 && s.DeletedPaths.Count > 0);
        Assert.Empty(deleted.Items);

        // Now watch subfolders.
        watcher.StartWatching(watchDir, watchSubfolders: true, SortMode.Name);
        var withSub = await WaitForSnapshotAsync(
            snapshots,
            signal,
            s => s.Kind == FolderSnapshotKind.Initial && s.Items.Any(i => i.FileName == "sub.png"));
        Assert.Single(withSub.Items);
    }

    [Fact]
    public async Task ThumbnailCache_EnforcesBoundedLruAndNoLocking()
    {
        var loader = new ImageLoaderService();
        using var cache = new ThumbnailCache(loader, capacity: 4, targetHeight: 32, maxWidth: 64, maxConcurrency: 2);

        var keys = new List<ThumbnailCacheKey>();
        for (int i = 0; i < 6; i++)
        {
            string p = WritePng(Path.Combine(_tempRoot, $"thumb_{i}.png"), 40, 30, Colors.SlateBlue);
            var info = new FileInfo(p);
            keys.Add(new ThumbnailCacheKey(p, info.Length, info.LastWriteTimeUtc.Ticks));
        }

        foreach (var key in keys)
        {
            var bmp = await cache.GetOrLoadAsync(key, CancellationToken.None);
            Assert.NotNull(bmp);
            Assert.True(bmp!.IsFrozen);
        }

        Assert.Equal(4, cache.Count);
        Assert.False(cache.TryGetCached(keys[0], out _));
        Assert.False(cache.TryGetCached(keys[1], out _));
        Assert.True(cache.TryGetCached(keys[5], out _));

        // Verify no file locks held.
        foreach (var key in keys)
        {
            File.Delete(key.FullPath);
            Assert.False(File.Exists(key.FullPath));
        }
    }

    [Fact]
    public void SettingsService_RoundTripsAndSanitizesCorruptJson()
    {
        string path = Path.Combine(_tempRoot, "settings", "settings.json");
        var service = new SettingsService(path);

        var saved = new AppSettings
        {
            DefaultFolder = _tempRoot,
            OpenPickerOnLaunch = false,
            LastWatchedFolder = _tempRoot,
            SortMode = SortMode.DateModified,
            Theme = ThemeMode.Light,
            AlwaysOnTop = true,
            WatchSubfolders = true,
            WindowLeft = 100,
            WindowTop = 80,
            WindowWidth = 1280,
            WindowHeight = 800,
            IsMaximized = false
        };

        service.Save(saved);
        var loaded = service.Load();

        Assert.Equal(saved.DefaultFolder, loaded.DefaultFolder);
        Assert.False(loaded.OpenPickerOnLaunch);
        Assert.Equal(saved.LastWatchedFolder, loaded.LastWatchedFolder);
        Assert.Equal(SortMode.DateModified, loaded.SortMode);
        Assert.Equal(ThemeMode.Light, loaded.Theme);
        Assert.True(loaded.AlwaysOnTop);
        Assert.True(loaded.WatchSubfolders);
        Assert.Equal(100, loaded.WindowLeft);
        Assert.Equal(80, loaded.WindowTop);
        Assert.Equal(1280, loaded.WindowWidth);
        Assert.Equal(800, loaded.WindowHeight);

        File.WriteAllText(path, "{ broken json");
        var fallback = service.Load();
        Assert.Null(fallback.DefaultFolder);
        Assert.True(fallback.OpenPickerOnLaunch);
        Assert.Equal(SortMode.Name, fallback.SortMode);
        Assert.Equal(ThemeMode.Dark, fallback.Theme);
        Assert.Equal(1120, fallback.WindowWidth);
    }

    [Fact]
    public async Task MainViewModel_DefaultFolderOpensInAppDirectoryAndSwitchesLessons()
    {
        string globalRoot = Path.Combine(_tempRoot, "whiteboards");
        string lesson1 = Path.Combine(globalRoot, "Lesson 1");
        string lesson2 = Path.Combine(globalRoot, "Lesson 2");
        string lessonEmpty = Path.Combine(globalRoot, "Lesson 3 - New");
        Directory.CreateDirectory(lesson1);
        Directory.CreateDirectory(lesson2);
        Directory.CreateDirectory(lessonEmpty);

        WritePng(Path.Combine(lesson1, "01.png"), 10, 10, Colors.SteelBlue);
        await Task.Delay(30);
        WritePng(Path.Combine(lesson2, "01.png"), 14, 14, Colors.SeaGreen);
        WritePng(Path.Combine(lesson2, "02.png"), 14, 14, Colors.DarkOrange);

        string settingsPath = Path.Combine(_tempRoot, "startup_settings.json");
        var settingsService = new SettingsService(settingsPath);
        var initial = new AppSettings
        {
            DefaultFolder = globalRoot,
            LastWatchedFolder = lesson1, // simulate having watched a specific lesson last time
            OpenPickerOnLaunch = true
        };

        using var watcher = new FolderWatcherService(TimeSpan.FromMilliseconds(250));
        using var vm = new MainViewModel(
            watcher: watcher,
            settingsService: settingsService,
            initialSettings: initial,
            dispatch: action => action());

        // On launch, shows the global DefaultFolder directory — NOT last night's specific lesson!
        vm.InitializeFromStartup(commandLinePath: null);
        await WaitUntilAsync(() => vm.IsFolderBrowserOpen && vm.BrowserFolders.Count == 3);
        Assert.Equal(globalRoot, vm.BrowserFolder);
        Assert.Null(vm.WatchedFolder);

        // Search filter narrows displayed lessons immediately.
        vm.BrowserSearchText = "Lesson 2";
        Assert.Single(vm.BrowserFolders);
        Assert.Equal("Lesson 2", vm.BrowserFolders[0].Name);
        Assert.Equal("2 boards", vm.BrowserFolders[0].BadgeText);

        // Selecting Lesson 2 opens and watches it immediately.
        vm.SelectBrowserFolder(vm.BrowserFolders[0]);
        await WaitUntilAsync(() => !vm.IsFolderBrowserOpen && vm.WatchedFolder == lesson2 && vm.Items.Count == 2);
        Assert.Equal("1 / 2", vm.CounterText);

        // Clicking Browse Folders (B) while watching Lesson 2 returns to the parent global directory!
        vm.OpenFolderBrowserSmart();
        await WaitUntilAsync(() => vm.IsFolderBrowserOpen && vm.BrowserFolders.Count == 3);
        Assert.Equal(globalRoot, vm.BrowserFolder);
        Assert.True(vm.BrowserFolders.Single(f => f.Name == "Lesson 2").IsCurrent);

        // CLI path bypasses the browser and opens directly.
        vm.InitializeFromStartup(commandLinePath: lesson1);
        Assert.False(vm.IsFolderBrowserOpen);
        Assert.Equal(lesson1, vm.WatchedFolder);

        // Opening the global root directly (with no direct images, only subfolders) auto-shows the browser.
        vm.OpenFolder(globalRoot);
        await WaitUntilAsync(() => vm.IsFolderBrowserOpen && vm.BrowserFolder == globalRoot);

        // Turning OpenPickerOnLaunch off opens DefaultFolder directly without redirecting only when watching subfolders.
        vm.OpenPickerOnLaunch = false;
        vm.WatchSubfolders = true;
        using var vmDirect = new MainViewModel(
            settingsService: settingsService,
            dispatch: action => action());
        vmDirect.InitializeFromStartup(commandLinePath: null);
        Assert.False(vmDirect.IsFolderBrowserOpen);
        Assert.Equal(globalRoot, vmDirect.WatchedFolder);
    }

    [Fact]
    public async Task MainViewModel_GoToDefaultFolder_HandlesBrowseFlatMissingAndBrowserJump()
    {
        string globalRoot = Path.Combine(_tempRoot, "home_whiteboards");
        string lesson1 = Path.Combine(globalRoot, "Lesson 1");
        string nestedTopic = Path.Combine(globalRoot, "Topic A");
        string nestedLesson = Path.Combine(nestedTopic, "Sub 1");
        string flatDefault = Path.Combine(_tempRoot, "flat_default");
        string otherFolder = Path.Combine(_tempRoot, "other_folder");
        Directory.CreateDirectory(lesson1);
        Directory.CreateDirectory(nestedLesson);
        Directory.CreateDirectory(flatDefault);
        Directory.CreateDirectory(otherFolder);

        WritePng(Path.Combine(lesson1, "01.png"), 10, 10, Colors.SteelBlue);
        WritePng(Path.Combine(nestedLesson, "01.png"), 10, 10, Colors.SeaGreen);
        WritePng(Path.Combine(flatDefault, "flat.png"), 10, 10, Colors.Goldenrod);
        WritePng(Path.Combine(otherFolder, "other.png"), 10, 10, Colors.Purple);

        var toasts = new List<string>();
        string settingsPath = Path.Combine(_tempRoot, "home_settings.json");
        using var watcher = new FolderWatcherService(TimeSpan.FromMilliseconds(250));
        using var vm = new MainViewModel(
            watcher: watcher,
            settingsService: new SettingsService(settingsPath),
            initialSettings: new AppSettings(),
            dispatch: action => action());
        vm.ToastTriggered += (_, t) => toasts.Add(t);

        // No default folder configured -> disabled and helpful tooltip/toast.
        Assert.False(vm.CanGoToDefaultFolder);
        Assert.False(vm.GoToDefaultFolderCommand.CanExecute(null));
        Assert.Contains("Settings", vm.HomeTooltip);
        vm.GoToDefaultFolder();
        Assert.Contains("No default folder set", toasts);

        // Configure default folder with subfolders; enable both WatchSubfolders and OpenPickerOnLaunch.
        vm.DefaultFolder = globalRoot;
        vm.WatchSubfolders = true;
        vm.OpenPickerOnLaunch = true;
        Assert.True(vm.CanGoToDefaultFolder);
        Assert.True(vm.GoToDefaultFolderCommand.CanExecute(null));
        Assert.Contains(globalRoot, vm.HomeTooltip);

        // Watching another folder, open Settings, press Home -> closes Settings and opens browser at DefaultFolder.
        vm.OpenFolder(otherFolder);
        await WaitUntilAsync(() => vm.WatchedFolder == otherFolder);
        vm.IsSettingsOpen = true;
        vm.BrowserSearchText = "stale";
        vm.GoToDefaultFolderCommand.Execute(null);
        await WaitUntilAsync(() => !vm.IsSettingsOpen && vm.IsFolderBrowserOpen && vm.BrowserFolder == globalRoot);
        Assert.Equal(string.Empty, vm.BrowserSearchText);
        Assert.False(vm.CanBrowserJumpToDefault);
        Assert.Contains("At default folder", vm.BrowserHomeTooltip);

        // Navigate deeper in browser -> Home button in browser jumps straight back to DefaultFolder.
        vm.BrowseFolder(nestedTopic);
        await WaitUntilAsync(() => vm.BrowserFolder == nestedTopic && vm.CanBrowserJumpToDefault);
        vm.BrowserSearchText = "Sub";
        vm.BrowserGoToDefaultCommand.Execute(null);
        await WaitUntilAsync(() => vm.BrowserFolder == globalRoot);
        Assert.Equal(string.Empty, vm.BrowserSearchText);

        // With OpenPickerOnLaunch OFF and WatchSubfolders ON, Home watches DefaultFolder directly.
        vm.OpenPickerOnLaunch = false;
        vm.GoToDefaultFolderCommand.Execute(null);
        Assert.False(vm.IsFolderBrowserOpen);
        Assert.Equal(globalRoot, vm.WatchedFolder);
        vm.GoToDefaultFolderCommand.Execute(null);
        Assert.Contains("Already at default folder", toasts);

        // Flat default folder (no subfolders) opens directly even when OpenPickerOnLaunch is ON.
        vm.OpenPickerOnLaunch = true;
        vm.DefaultFolder = flatDefault;
        vm.GoToDefaultFolderCommand.Execute(null);
        await WaitUntilAsync(() => !vm.IsFolderBrowserOpen && vm.WatchedFolder == flatDefault && vm.Items.Count == 1);

        // Missing default folder fails gracefully and refreshes CanExecute.
        Directory.Delete(flatDefault, recursive: true);
        vm.GoToDefaultFolder();
        Assert.Contains("Default folder not found", toasts);
        Assert.False(vm.CanGoToDefaultFolder);
        Assert.False(vm.GoToDefaultFolderCommand.CanExecute(null));
        Assert.Contains("not found", vm.HomeTooltip);
    }

    [Fact]
    public void FolderBrowserService_SortsFiltersAndCountsNestedFolders()
    {
        string root = Path.Combine(_tempRoot, "lessons");
        string l2 = Path.Combine(root, "Lesson 2");
        string l10 = Path.Combine(root, "Lesson 10");
        string nestedGroup = Path.Combine(root, "Archive");
        string nestedSub = Path.Combine(nestedGroup, "Old 1");
        string hiddenDot = Path.Combine(root, ".internal");
        Directory.CreateDirectory(l2);
        Directory.CreateDirectory(l10);
        Directory.CreateDirectory(nestedSub);
        Directory.CreateDirectory(hiddenDot);

        string p1 = WritePng(Path.Combine(l2, "board1.png"), 8, 8, Colors.Blue);
        string p2 = WritePng(Path.Combine(l10, "board1.png"), 8, 8, Colors.Red);
        string p3 = WritePng(Path.Combine(nestedSub, "old.png"), 8, 8, Colors.Gray);
        WritePng(Path.Combine(hiddenDot, "skip.png"), 8, 8, Colors.Black);

        var tBase = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
        Directory.SetLastWriteTimeUtc(l2, tBase);
        Directory.SetLastWriteTimeUtc(l10, tBase);
        Directory.SetLastWriteTimeUtc(nestedGroup, tBase);
        Directory.SetLastWriteTimeUtc(nestedSub, tBase);
        File.SetLastWriteTimeUtc(p1, tBase.AddMinutes(5));
        File.SetLastWriteTimeUtc(p2, tBase.AddMinutes(20));
        File.SetLastWriteTimeUtc(p3, tBase.AddMinutes(1));

        var service = new FolderBrowserService();
        var byName = service.ListSubfolders(root, FolderSortMode.Name);
        Assert.Equal(new[] { "Archive", "Lesson 2", "Lesson 10" }, byName.Select(e => e.Name));
        Assert.True(byName[0].IsNavigationOnly);
        Assert.Equal("1 folder • 1 board", byName[0].BadgeText);
        Assert.Equal("1 board", byName[1].BadgeText);
        Assert.NotNull(byName[0].PreviewImage);

        var byRecent = service.ListSubfolders(root, FolderSortMode.Recent);
        Assert.Equal("Lesson 10", byRecent[0].Name);
        Assert.Equal("Lesson 2", byRecent[1].Name);
    }

    [Fact]
    public async Task MainViewModel_HandlesAutoFollowBannerDeleteAndEmptyRecovery()
    {
        string boardDir = Path.Combine(_tempRoot, "board");
        Directory.CreateDirectory(boardDir);
        WritePng(Path.Combine(boardDir, "1.png"), 12, 12, Colors.Navy);
        WritePng(Path.Combine(boardDir, "2.png"), 12, 12, Colors.ForestGreen);

        string settingsPath = Path.Combine(_tempRoot, "vm_settings.json");
        using var watcher = new FolderWatcherService(TimeSpan.FromMilliseconds(250));
        using var vm = new MainViewModel(
            watcher: watcher,
            settingsService: new SettingsService(settingsPath),
            dispatch: action => action());

        var toasts = new List<string>();
        vm.ToastTriggered += (_, t) => toasts.Add(t);

        vm.OpenFolder(boardDir);
        await WaitUntilAsync(() => vm.Items.Count == 2 && vm.CurrentImage is not null);
        Assert.Equal("1 / 2", vm.CounterText);
        Assert.DoesNotContain(toasts, t => t.StartsWith("New image"));

        // Auto-Follow ON: new slide jumps straight to 3 / 3 with toast.
        string file3 = WritePng(Path.Combine(boardDir, "3.png"), 16, 16, Colors.OrangeRed);
        await WaitUntilAsync(() => vm.Items.Count == 3 && vm.CurrentFileName == "3.png" && vm.CurrentImage?.PixelWidth == 16);
        Assert.Equal("3 / 3", vm.CounterText);
        Assert.Contains(toasts, t => t.Contains("New image") && t.Contains("3 / 3"));

        // Auto-Follow OFF: stay on 3 / 3, show clickable Jump banner.
        vm.AutoFollow = false;
        string file4 = WritePng(Path.Combine(boardDir, "4.png"), 20, 20, Colors.Magenta);
        await WaitUntilAsync(() => vm.Items.Count == 4 && vm.HasNewImageBanner);
        Assert.Equal("3 / 4", vm.CounterText);
        Assert.Equal("3.png", vm.CurrentFileName);

        vm.JumpToLatestCommand.Execute(null);
        await WaitUntilAsync(() => vm.CurrentFileName == "4.png" && vm.CurrentImage?.PixelWidth == 20);
        Assert.False(vm.HasNewImageBanner);
        Assert.Equal("4 / 4", vm.CounterText);

        // Delete currently viewed image -> steps cleanly to 3 / 3.
        File.Delete(file4);
        await WaitUntilAsync(() => vm.Items.Count == 3 && vm.CurrentFileName == "3.png");
        Assert.Equal("3 / 3", vm.CounterText);

        // Delete non-current image (1.png) -> stays on 3.png (now 2 / 2).
        File.Delete(Path.Combine(boardDir, "1.png"));
        await WaitUntilAsync(() => vm.Items.Count == 2 && vm.CounterText == "2 / 2");
        Assert.Equal("3.png", vm.CurrentFileName);

        // Delete remaining -> waiting state.
        File.Delete(Path.Combine(boardDir, "2.png"));
        File.Delete(file3);
        await WaitUntilAsync(() => vm.IsWaitingForImages && vm.CurrentImage is null);
        Assert.Equal("0 / 0", vm.CounterText);

        // Adding while empty auto-displays even when AutoFollow is OFF.
        WritePng(Path.Combine(boardDir, "fresh.png"), 24, 18, Colors.Cyan);
        await WaitUntilAsync(() => vm.HasImages && vm.CurrentFileName == "fresh.png" && vm.CurrentImage?.PixelWidth == 24);
        Assert.Equal("1 / 1", vm.CounterText);
    }

    [Fact]
    public void ImageZoomState_CaptureAndComputeTranslate_RoundTripsAndClampsAcrossResize()
    {
        Assert.Null(ImageZoomState.Capture(1.0, 0, 0, 1000, 600));
        Assert.Null(ImageZoomState.Capture(1.02, 0, 0, 1000, 600));
        Assert.Null(ImageZoomState.Capture(2.0, -100, -50, 0, 600));
        Assert.Null(ImageZoomState.Capture(2.0, -100, -50, 1000, 0));

        // Left edge at 2x zoom on 1000x600 viewport.
        var leftEdge = ImageZoomState.Capture(2.0, 0.0, 0.0, 1000.0, 600.0);
        Assert.NotNull(leftEdge);
        Assert.Equal(0.25, leftEdge!.Value.CenterX, precision: 6);
        Assert.Equal(0.25, leftEdge.Value.CenterY, precision: 6);
        var (lx, ly) = leftEdge.Value.ComputeTranslate(1000.0, 600.0);
        Assert.Equal(0.0, lx, precision: 6);
        Assert.Equal(0.0, ly, precision: 6);

        // Right/bottom edge at 2x zoom.
        var bottomRight = ImageZoomState.Capture(2.0, -1000.0, -600.0, 1000.0, 600.0);
        Assert.NotNull(bottomRight);
        Assert.Equal(0.75, bottomRight!.Value.CenterX, precision: 6);
        Assert.Equal(0.75, bottomRight.Value.CenterY, precision: 6);
        var (rx, ry) = bottomRight.Value.ComputeTranslate(1000.0, 600.0);
        Assert.Equal(-1000.0, rx, precision: 6);
        Assert.Equal(-600.0, ry, precision: 6);

        // Arbitrary focal point scales proportionally when viewport resizes.
        var arbitrary = ImageZoomState.Capture(2.5, -420.0, -310.0, 1000.0, 600.0);
        Assert.NotNull(arbitrary);
        var (ax, ay) = arbitrary!.Value.ComputeTranslate(1000.0, 600.0);
        Assert.Equal(-420.0, ax, precision: 6);
        Assert.Equal(-310.0, ay, precision: 6);
        var (scaledX, scaledY) = arbitrary.Value.ComputeTranslate(2000.0, 1200.0);
        Assert.Equal(-840.0, scaledX, precision: 6);
        Assert.Equal(-620.0, scaledY, precision: 6);

        // Out-of-bounds focal point clamps cleanly inside viewport.
        var clamped = new ImageZoomState(2.0, 1.0, 0.0);
        var (cx, cy) = clamped.ComputeTranslate(800.0, 600.0);
        Assert.Equal(-800.0, cx, precision: 6);
        Assert.Equal(0.0, cy, precision: 6);

        Assert.Equal((0.0, 0.0), new ImageZoomState(1.0, 0.2, 0.8).ComputeTranslate(800.0, 600.0));
        Assert.Equal((0.0, 0.0), new ImageZoomState(2.0, 0.5, 0.5).ComputeTranslate(0.0, 600.0));
    }

    [Fact]
    public async Task MainViewModel_RemembersZoomStatePerImageAcrossNavigationRenameDeleteAndFolderChange()
    {
        string boardDir = Path.Combine(_tempRoot, "zoom_board");
        string otherDir = Path.Combine(_tempRoot, "zoom_other");
        Directory.CreateDirectory(boardDir);
        Directory.CreateDirectory(otherDir);

        string img1 = WritePng(Path.Combine(boardDir, "1.png"), 12, 12, Colors.Navy);
        string img2 = WritePng(Path.Combine(boardDir, "2.png"), 12, 12, Colors.ForestGreen);
        string img3 = WritePng(Path.Combine(boardDir, "3.png"), 12, 12, Colors.Coral);
        WritePng(Path.Combine(otherDir, "other.png"), 12, 12, Colors.SlateGray);

        var transitions = new List<SlideTransitionEventArgs>();
        string settingsPath = Path.Combine(_tempRoot, "zoom_settings.json");
        using var watcher = new FolderWatcherService(TimeSpan.FromMilliseconds(250));
        using var vm = new MainViewModel(
            watcher: watcher,
            settingsService: new SettingsService(settingsPath),
            dispatch: action => action());
        vm.SlideDisplayed += (_, e) => transitions.Add(e);

        vm.OpenFolder(boardDir);
        await WaitUntilAsync(() => transitions.Count == 1 && vm.CurrentFileName == "1.png");
        Assert.Equal(img1, transitions[^1].ImagePath);
        Assert.Null(transitions[^1].RestoreZoomState);

        // Save zoom on 1.png (also verifies clamping to [0, 1]).
        vm.SaveZoomState(img1, new ImageZoomState(2.5, 0.75, 0.25));
        vm.SaveZoomState(img3, new ImageZoomState(3.0, 1.5, -0.5));
        Assert.Equal(new ImageZoomState(3.0, 1.0, 0.0), vm.GetSavedZoomState(img3));
        vm.SaveZoomState(img3, new ImageZoomState(1.0, 0.5, 0.5));
        Assert.Null(vm.GetSavedZoomState(img3));

        // Switch to 2.png (never zoomed) -> restores null, keeps 1.png zoom intact.
        vm.GoNext();
        await WaitUntilAsync(() => transitions.Count == 2 && vm.CurrentFileName == "2.png");
        Assert.True(transitions[^1].ResetZoom);
        Assert.Null(transitions[^1].RestoreZoomState);
        Assert.Equal(new ImageZoomState(2.5, 0.75, 0.25), vm.GetSavedZoomState(img1));

        // Zoom in on 2.png, switch to 3.png, return to 2.png, then jump to 1.png.
        var zoom2 = new ImageZoomState(1.8, 0.3, 0.8);
        vm.SaveZoomState(img2, zoom2);

        vm.GoNext();
        await WaitUntilAsync(() => transitions.Count == 3 && vm.CurrentFileName == "3.png");
        Assert.Null(transitions[^1].RestoreZoomState);

        vm.GoPrevious();
        await WaitUntilAsync(() => transitions.Count == 4 && vm.CurrentFileName == "2.png");
        Assert.True(transitions[^1].ResetZoom);
        Assert.Equal(zoom2, transitions[^1].RestoreZoomState);

        vm.GoFirst();
        await WaitUntilAsync(() => transitions.Count == 5 && vm.CurrentFileName == "1.png");
        Assert.True(transitions[^1].ResetZoom);
        Assert.Equal(new ImageZoomState(2.5, 0.75, 0.25), transitions[^1].RestoreZoomState);

        // Explicit zoom reset clears only the active image's saved zoom.
        vm.ResetZoomCommand.Execute(null);
        Assert.Null(vm.GetSavedZoomState(img1));
        Assert.Equal(zoom2, vm.GetSavedZoomState(img2));

        // Navigate back to 2.png and rename it -> zoom migrates to new path.
        vm.GoNext();
        await WaitUntilAsync(() => transitions.Count == 6 && vm.CurrentFileName == "2.png");
        Assert.Equal(zoom2, transitions[^1].RestoreZoomState);

        string img2Renamed = Path.Combine(boardDir, "2_renamed.png");
        File.Move(img2, img2Renamed);
        await WaitUntilAsync(() => vm.CurrentFileName == "2_renamed.png");
        Assert.Null(vm.GetSavedZoomState(img2));
        Assert.Equal(zoom2, vm.GetSavedZoomState(img2Renamed));

        // Modifying 2_renamed.png keeps live zoom (resetZoom: false).
        int countBeforeModify = transitions.Count;
        await Task.Delay(50);
        WritePng(img2Renamed, 16, 16, Colors.DarkGreen);
        await WaitUntilAsync(() => transitions.Count > countBeforeModify && vm.CurrentImage?.PixelWidth == 16);
        Assert.False(transitions[^1].ResetZoom);
        Assert.Equal(zoom2, vm.GetSavedZoomState(img2Renamed));

        // New image arrival with Auto-Follow ON opens at default fit, while returning to 2_renamed.png restores zoom.
        int countBeforeAdd = transitions.Count;
        WritePng(Path.Combine(boardDir, "4.png"), 18, 18, Colors.Gold);
        await WaitUntilAsync(() => transitions.Count > countBeforeAdd && vm.CurrentFileName == "4.png");
        Assert.True(transitions[^1].ResetZoom);
        Assert.Null(transitions[^1].RestoreZoomState);

        int countBeforeReturn = transitions.Count;
        vm.SelectItem(vm.Items.Single(i => i.FileName == "2_renamed.png"));
        await WaitUntilAsync(() => transitions.Count > countBeforeReturn && vm.CurrentFileName == "2_renamed.png");
        Assert.True(transitions[^1].ResetZoom);
        Assert.Equal(zoom2, transitions[^1].RestoreZoomState);

        // Deleting 2_renamed.png removes its saved zoom state.
        File.Delete(img2Renamed);
        await WaitUntilAsync(() => vm.Items.All(i => i.FileName != "2_renamed.png"));
        Assert.Null(vm.GetSavedZoomState(img2Renamed));

        // Opening another folder clears saved zoom states.
        vm.SaveZoomState(img3, new ImageZoomState(2.2, 0.4, 0.6));
        vm.OpenFolder(otherDir);
        await WaitUntilAsync(() => vm.WatchedFolder == otherDir);
        Assert.Null(vm.GetSavedZoomState(img3));
    }

    [Fact]
    public void BidiText_LeavesLtrStringsUnchanged_AndIsolatesRtlPathsAndNames()
    {
        const char LRM = BidiText.LeftToRightMark;
        const char RLM = BidiText.RightToLeftMark;

        // Pure LTR strings pass through untouched with no invisible characters.
        string asciiPath = @"C:\Users\Daniel\AppData\Local\LiveBoard\settings.json";
        Assert.Equal(asciiPath, BidiText.FormatPath(asciiPath));
        Assert.Equal(asciiPath, BidiText.FormatPath(asciiPath, lastSegmentIsFileName: true));
        Assert.Equal("Lesson 1", BidiText.FormatSegment("Lesson 1"));
        Assert.Equal("slide_01.png", BidiText.FormatFileName("slide_01.png"));
        Assert.Equal(string.Empty, BidiText.FormatPath(null));

        // Hebrew multi-segment path keeps separators surrounded by LRM and brackets closed by RLM.
        string hebrewPath = @"G:\My Drive\Projects\Gemini Whiteboards\מד״ר מ (104136)\גיליונות 3-4";
        string formatted = BidiText.FormatPath(hebrewPath);
        Assert.Equal(
            $"{LRM}G:{LRM}\\{LRM}My Drive{LRM}\\{LRM}Projects{LRM}\\{LRM}Gemini Whiteboards{LRM}\\{LRM}{RLM}מד״ר מ (104136){RLM}{LRM}\\{LRM}{RLM}גיליונות 3-4{RLM}{LRM}",
            formatted);
        Assert.DoesNotContain($"{LRM}{LRM}", formatted, StringComparison.Ordinal);
        Assert.DoesNotContain($"{RLM}{RLM}", formatted, StringComparison.Ordinal);

        // Relative file path isolates RTL folder segments and keeps the extension outside the RTL stem.
        string relPath = @"מד״ר מ (104136)\גיליונות 3-4\סיכום (1).png";
        Assert.Equal(
            $"{LRM}{RLM}מד״ר מ (104136){RLM}{LRM}\\{LRM}{RLM}גיליונות 3-4{RLM}{LRM}\\{LRM}{RLM}סיכום (1){RLM}{LRM}.png{LRM}",
            BidiText.FormatPath(relPath, lastSegmentIsFileName: true));

        // Dotted folder names with an RTL prefix before an ASCII suffix also keep trailing brackets paired.
        string dottedDir = @"G:\מד״ר מ (104136).v2";
        Assert.Equal($"{LRM}G:{LRM}\\{LRM}{RLM}מד״ר מ (104136){RLM}{LRM}.v2{LRM}", BidiText.FormatPath(dottedDir));

        // UNC paths, forward slashes, and trailing separators do not introduce duplicate LRMs.
        string unc = @"\\server\share\מד״ר מ (104136)\גיליונות 3-4\";
        string uncFormatted = BidiText.FormatPath(unc);
        Assert.DoesNotContain($"{LRM}{LRM}", uncFormatted, StringComparison.Ordinal);
        Assert.StartsWith($"{LRM}\\{LRM}\\{LRM}server{LRM}\\{LRM}share", uncFormatted, StringComparison.Ordinal);
        Assert.EndsWith($"{RLM}גיליונות 3-4{RLM}{LRM}\\{LRM}", uncFormatted, StringComparison.Ordinal);

        string forward = "G:/My Drive/מד״ר מ (104136)/גיליונות 3-4";
        Assert.Contains($"{LRM}/{LRM}", BidiText.FormatPath(forward), StringComparison.Ordinal);

        // Mixed RTL/LTR segments choose start/end marks independently.
        Assert.Equal($"{RLM}גיליונות 3-4 (draft){LRM}", BidiText.FormatSegment("גיליונות 3-4 (draft)"));
        Assert.Equal($"01 - מד״ר מ (104136){RLM}{LRM}", BidiText.FormatSegment("01 - מד״ר מ (104136)"));
        Assert.Equal($"01 - גיליון{RLM}{LRM}", BidiText.FormatSegment("01 - גיליון"));
        Assert.Equal($"{RLM}סיכום (1){RLM}{LRM}.png{LRM}", BidiText.FormatFileName("סיכום (1).png"));
    }

    [Fact]
    public async Task MainViewModel_FormatsRtlDisplayMetadataWithoutMutatingRawPaths()
    {
        string rtlRoot = Path.Combine(_tempRoot, "מד״ר מ (104136)");
        string rtlLesson = Path.Combine(rtlRoot, "גיליונות 3-4");
        Directory.CreateDirectory(rtlLesson);
        WritePng(Path.Combine(rtlLesson, "סיכום (1).png"), 12, 12, Colors.SteelBlue);

        string settingsPath = Path.Combine(_tempRoot, "rtl_settings.json");
        using var watcher = new FolderWatcherService(TimeSpan.FromMilliseconds(250));
        using var vm = new MainViewModel(
            watcher: watcher,
            settingsService: new SettingsService(settingsPath),
            initialSettings: new AppSettings { DefaultFolder = rtlRoot },
            dispatch: action => action());

        vm.BrowseFolder(rtlLesson);
        await WaitUntilAsync(() => vm.BrowserFolder == rtlLesson);

        // Raw VM path properties stay clean for filesystem checks.
        Assert.Equal(rtlLesson, vm.BrowserFolder);
        Assert.Equal("גיליונות 3-4", vm.BrowserFolderName);
        Assert.Contains(BidiText.FormatPath(rtlRoot), vm.BrowserHomeTooltip);

        vm.OpenFolder(rtlLesson, allowAutoBrowserRedirect: false);
        await WaitUntilAsync(() => vm.Items.Count == 1 && vm.CurrentFileName == "סיכום (1).png");
        Assert.Equal(rtlLesson, vm.WatchedFolder);
        Assert.Contains(BidiText.FormatFileName("סיכום (1).png"), vm.WindowTitle);
        Assert.Contains(BidiText.FormatSegment("גיליונות 3-4"), vm.WindowTitle);
        Assert.Contains(BidiText.FormatPath("סיכום (1).png", lastSegmentIsFileName: true), vm.CurrentImageTooltip);
        Assert.Contains(BidiText.FormatPath(rtlRoot), vm.HomeTooltip);

        // Empty search message isolates Hebrew query text.
        vm.BrowserSearchText = "מד״ר מ (104136)";
        Assert.Equal($"No folders matching \"{BidiText.FormatSegment("מד״ר מ (104136)")}\"", vm.BrowserEmptyMessage);
    }

    [Fact]
    public async Task MainViewModel_DefaultFolderWatcher_NotifiesForUnwatchedChangesAndJumps()
    {
        string defaultRoot = Path.Combine(_tempRoot, "def_watch_root");
        string lesson1 = Path.Combine(defaultRoot, "Lesson 1");
        string lesson2 = Path.Combine(defaultRoot, "Lesson 2");
        string nestedDir = Path.Combine(defaultRoot, "Course A", "Topic 1");
        string outsideDir = Path.Combine(_tempRoot, "outside");
        Directory.CreateDirectory(lesson1);
        Directory.CreateDirectory(lesson2);
        Directory.CreateDirectory(nestedDir);
        Directory.CreateDirectory(outsideDir);

        WritePng(Path.Combine(lesson1, "l1_1.png"), 10, 10, Colors.SteelBlue);
        WritePng(Path.Combine(lesson2, "l2_1.png"), 10, 10, Colors.SeaGreen);
        WritePng(Path.Combine(outsideDir, "out_1.png"), 10, 10, Colors.SlateGray);

        var toasts = new List<string>();
        string settingsPath = Path.Combine(_tempRoot, "def_watch_settings.json");
        using var activeWatcher = new FolderWatcherService(TimeSpan.FromMilliseconds(200));
        using var defaultWatcher = new FolderWatcherService(TimeSpan.FromMilliseconds(200));
        using var vm = new MainViewModel(
            watcher: activeWatcher,
            settingsService: new SettingsService(settingsPath),
            initialSettings: new AppSettings { DefaultFolder = defaultRoot, OpenPickerOnLaunch = true },
            dispatch: action => action(),
            defaultFolderWatcher: defaultWatcher);
        vm.ToastTriggered += (_, t) => toasts.Add(t);

        // Start watching a folder completely outside DefaultFolder (e.g., via CLI).
        vm.InitializeFromStartup(commandLinePath: outsideDir);
        await WaitUntilAsync(() => vm.WatchedFolder == outsideDir && vm.Items.Count == 1);
        await Task.Delay(350);
        // Baseline scan must not trigger a pop-up.
        Assert.False(vm.HasDefaultFolderNotification);

        // Change inside the actively watched outside folder does not trigger default-folder pop-up.
        WritePng(Path.Combine(outsideDir, "out_2.png"), 12, 12, Colors.Gray);
        await WaitUntilAsync(() => vm.Items.Count == 2);
        await Task.Delay(350);
        Assert.False(vm.HasDefaultFolderNotification);

        // New image in Lesson 2 under DefaultFolder triggers corner pop-up even while watching outsideDir.
        string l2New = WritePng(Path.Combine(lesson2, "l2_2.png"), 14, 14, Colors.Coral);
        await WaitUntilAsync(() => vm.HasDefaultFolderNotification);
        Assert.Equal("New image", vm.DefaultFolderNotificationTitle);
        Assert.Equal("Lesson 2", vm.DefaultFolderNotificationFolder);
        Assert.Equal("l2_2.png", vm.DefaultFolderNotificationFile);
        Assert.Equal(lesson2, vm.DefaultFolderNotification!.FolderPath);
        Assert.Equal(l2New, vm.DefaultFolderNotification.ImagePath);

        // Notification must NOT auto-dismiss after waiting longer than the toast timeout.
        await Task.Delay(2500);
        Assert.True(vm.HasDefaultFolderNotification);

        // Second change in another unwatched folder updates headline with counts across folders.
        string nestedNew = WritePng(Path.Combine(nestedDir, "t1_1.png"), 16, 16, Colors.Gold);
        await WaitUntilAsync(() => vm.DefaultFolderNotification?.ImagePath == nestedNew);
        Assert.Equal("2 new images • 2 folders", vm.DefaultFolderNotificationTitle);
        Assert.Equal(Path.Combine("Course A", "Topic 1"), vm.DefaultFolderNotificationFolder);
        Assert.Equal("t1_1.png", vm.DefaultFolderNotificationFile);

        // Dismiss via X clears notification.
        vm.DismissDefaultFolderNotificationCommand.Execute(null);
        Assert.False(vm.HasDefaultFolderNotification);
        Assert.Null(vm.DefaultFolderNotification);

        // Jump opens the target folder and selects the exact image even when AutoFollow is OFF.
        vm.AutoFollow = false;
        string l1New = WritePng(Path.Combine(lesson1, "l1_2.png"), 18, 18, Colors.Orange);
        await WaitUntilAsync(() => vm.HasDefaultFolderNotification && vm.DefaultFolderNotification?.ImagePath == l1New);
        vm.JumpToDefaultFolderNotificationCommand.Execute(null);
        await WaitUntilAsync(() => vm.WatchedFolder == lesson1 && vm.CurrentFileName == "l1_2.png" && vm.CurrentImage?.PixelWidth == 18);
        Assert.False(vm.HasDefaultFolderNotification);
        Assert.Equal("2 / 2", vm.CounterText);

        // Change in actively watched Lesson 1 must NOT trigger default-folder pop-up.
        WritePng(Path.Combine(lesson1, "l1_3.png"), 12, 12, Colors.Teal);
        await WaitUntilAsync(() => vm.Items.Count == 3);
        await Task.Delay(350);
        Assert.False(vm.HasDefaultFolderNotification);

        // Pure deletion in Lesson 2 does NOT trigger a pop-up.
        File.Delete(l2New);
        await Task.Delay(400);
        Assert.False(vm.HasDefaultFolderNotification);

        // Modification in Lesson 2 triggers "Image updated".
        WritePng(Path.Combine(lesson2, "l2_1.png"), 20, 20, Colors.DarkRed);
        await WaitUntilAsync(() => vm.HasDefaultFolderNotification);
        Assert.Equal("Image updated", vm.DefaultFolderNotificationTitle);
        Assert.Equal("Lesson 2", vm.DefaultFolderNotificationFolder);
        Assert.Equal("l2_1.png", vm.DefaultFolderNotificationFile);

        // Manually opening Lesson 2 clears the notification pointing into Lesson 2.
        vm.OpenFolder(lesson2);
        await WaitUntilAsync(() => vm.WatchedFolder == lesson2);
        Assert.False(vm.HasDefaultFolderNotification);

        // Rename inside Lesson 1 (now unwatched) triggers "Image renamed".
        string l1Renamed = Path.Combine(lesson1, "l1_2_renamed.png");
        File.Move(l1New, l1Renamed);
        await WaitUntilAsync(() => vm.HasDefaultFolderNotification && vm.DefaultFolderNotification?.ImagePath == l1Renamed);
        Assert.Equal("Image renamed", vm.DefaultFolderNotificationTitle);
        Assert.Equal("l1_2_renamed.png", vm.DefaultFolderNotificationFile);

        // Watching DefaultFolder with WatchSubfolders=false still notifies on subfolders.
        vm.DismissDefaultFolderNotification();
        vm.WatchSubfolders = false;
        vm.OpenFolder(defaultRoot, allowAutoBrowserRedirect: false);
        await WaitUntilAsync(() => vm.WatchedFolder == defaultRoot);
        string rootDirect = WritePng(Path.Combine(defaultRoot, "direct.png"), 12, 12, Colors.Navy);
        await WaitUntilAsync(() => vm.Items.Any(i => i.FullPath == rootDirect));
        await Task.Delay(350);
        Assert.False(vm.HasDefaultFolderNotification);

        string subAgain = WritePng(Path.Combine(lesson1, "l1_sub.png"), 12, 12, Colors.Purple);
        await WaitUntilAsync(() => vm.HasDefaultFolderNotification && vm.DefaultFolderNotification?.ImagePath == subAgain);

        // Enabling WatchSubfolders while watching DefaultFolder dismisses the now-watched notification.
        vm.WatchSubfolders = true;
        Assert.False(vm.HasDefaultFolderNotification);
        WritePng(Path.Combine(lesson1, "l1_sub2.png"), 12, 12, Colors.Maroon);
        await WaitUntilAsync(() => vm.Items.Any(i => i.FileName == "l1_sub2.png"));
        await Task.Delay(350);
        Assert.False(vm.HasDefaultFolderNotification);

        // Jump on a direct image in DefaultFolder opens DefaultFolder directly without redirecting to browser.
        vm.WatchSubfolders = false;
        vm.OpenFolder(lesson2);
        await WaitUntilAsync(() => vm.WatchedFolder == lesson2);
        string directNew = WritePng(Path.Combine(defaultRoot, "direct_2.png"), 14, 14, Colors.Lime);
        await WaitUntilAsync(() => vm.HasDefaultFolderNotification && vm.DefaultFolderNotification?.ImagePath == directNew);
        Assert.Equal("def_watch_root", vm.DefaultFolderNotificationFolder);
        vm.JumpToDefaultFolderNotificationCommand.Execute(null);
        await WaitUntilAsync(() => !vm.IsFolderBrowserOpen && vm.WatchedFolder == defaultRoot && vm.CurrentFileName == "direct_2.png");

        // Jump when notified image was deleted before clicking opens its folder gracefully and toasts.
        string vanished = WritePng(Path.Combine(lesson2, "vanished.png"), 10, 10, Colors.Black);
        await WaitUntilAsync(() => vm.HasDefaultFolderNotification && vm.DefaultFolderNotification?.ImagePath == vanished);
        File.Delete(vanished);
        await Task.Delay(350);
        Assert.True(vm.HasDefaultFolderNotification); // Deletion does not auto-dismiss existing pop-up.
        vm.JumpToDefaultFolderNotificationCommand.Execute(null);
        await WaitUntilAsync(() => vm.WatchedFolder == lesson2);
        Assert.False(vm.HasDefaultFolderNotification);
        Assert.Contains(toasts, t => t.Contains("Image was removed"));

        // Clearing DefaultFolder stops watching and dismisses any active notification.
        string lastAlert = WritePng(Path.Combine(lesson1, "last_alert.png"), 10, 10, Colors.Olive);
        await WaitUntilAsync(() => vm.HasDefaultFolderNotification && vm.DefaultFolderNotification?.ImagePath == lastAlert);
        vm.DefaultFolder = null;
        Assert.False(vm.HasDefaultFolderNotification);
        WritePng(Path.Combine(lesson1, "after_clear.png"), 10, 10, Colors.Pink);
        await Task.Delay(400);
        Assert.False(vm.HasDefaultFolderNotification);
    }

    [Fact]
    public async Task MainViewModel_DefaultFolderNotification_FormatsRtlMetadataWithoutMutatingPaths()
    {
        string rtlRoot = Path.Combine(_tempRoot, "מד״ר מ (104136)");
        string rtlLesson1 = Path.Combine(rtlRoot, "גיליון 1");
        string rtlLesson2 = Path.Combine(rtlRoot, "גיליונות 3-4");
        Directory.CreateDirectory(rtlLesson1);
        Directory.CreateDirectory(rtlLesson2);
        WritePng(Path.Combine(rtlLesson1, "לוח (1).png"), 10, 10, Colors.SteelBlue);

        string settingsPath = Path.Combine(_tempRoot, "rtl_notify_settings.json");
        using var activeWatcher = new FolderWatcherService(TimeSpan.FromMilliseconds(200));
        using var defaultWatcher = new FolderWatcherService(TimeSpan.FromMilliseconds(200));
        using var vm = new MainViewModel(
            watcher: activeWatcher,
            settingsService: new SettingsService(settingsPath),
            initialSettings: new AppSettings { DefaultFolder = rtlRoot },
            dispatch: action => action(),
            defaultFolderWatcher: defaultWatcher);

        vm.InitializeFromStartup(commandLinePath: rtlLesson1);
        await WaitUntilAsync(() => vm.WatchedFolder == rtlLesson1);
        await Task.Delay(350);

        string rtlImg = WritePng(Path.Combine(rtlLesson2, "סיכום (1).png"), 12, 12, Colors.SeaGreen);
        await WaitUntilAsync(() => vm.HasDefaultFolderNotification);

        Assert.Equal(rtlLesson2, vm.DefaultFolderNotification!.FolderPath);
        Assert.Equal(rtlImg, vm.DefaultFolderNotification.ImagePath);
        Assert.Equal(BidiText.FormatPath("גיליונות 3-4"), vm.DefaultFolderNotificationFolder);
        Assert.Equal(BidiText.FormatFileName("סיכום (1).png"), vm.DefaultFolderNotificationFile);
        Assert.Equal(BidiText.FormatPath(rtlImg, lastSegmentIsFileName: true), vm.DefaultFolderNotificationTooltip);
    }

    private static async Task<FolderSnapshotEventArgs> WaitForSnapshotAsync(
        List<FolderSnapshotEventArgs> snapshots,
        SemaphoreSlim signal,
        Func<FolderSnapshotEventArgs, bool> predicate,
        int timeoutMs = 4000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (true)
        {
            lock (snapshots)
            {
                var match = snapshots.LastOrDefault(predicate);
                if (match is not null)
                {
                    return match;
                }
            }

            int remaining = (int)(deadline - Environment.TickCount64);
            if (remaining <= 0)
            {
                throw new TimeoutException("Timed out waiting for expected folder snapshot.");
            }

            await signal.WaitAsync(Math.Min(remaining, 150));
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition, int timeoutMs = 5000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (!condition())
        {
            if (Environment.TickCount64 >= deadline)
            {
                throw new TimeoutException("Timed out waiting for condition.");
            }

            await Task.Delay(30);
        }
    }

    private static BitmapSource CreateSolidBitmap(int width, int height, Color color)
    {
        int stride = width * 4;
        byte[] pixels = new byte[height * stride];
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = color.B;
            pixels[i + 1] = color.G;
            pixels[i + 2] = color.R;
            pixels[i + 3] = 255;
        }

        var bmp = BitmapSource.Create(
            width,
            height,
            96,
            96,
            PixelFormats.Bgra32,
            null,
            pixels,
            stride);
        bmp.Freeze();
        return bmp;
    }

    private static string WritePng(string path, int width, int height, Color color)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(CreateSolidBitmap(width, height, color)));
        using var fs = File.Create(path);
        encoder.Save(fs);
        return path;
    }

    private static string WriteJpeg(string path, int width, int height, Color color)
    {
        var encoder = new JpegBitmapEncoder { QualityLevel = 90 };
        encoder.Frames.Add(BitmapFrame.Create(CreateSolidBitmap(width, height, color)));
        using var fs = File.Create(path);
        encoder.Save(fs);
        return path;
    }

    private static string WriteMinimalWebp(string path)
    {
        // Valid 1x1 lossless WebP (VP8L) image, 30 bytes.
        byte[] bytes =
        {
            0x52, 0x49, 0x46, 0x46, 0x16, 0x00, 0x00, 0x00,
            0x57, 0x45, 0x42, 0x50, 0x56, 0x50, 0x38, 0x4C,
            0x0A, 0x00, 0x00, 0x00, 0x2F, 0x00, 0x00, 0x00,
            0x10, 0x07, 0x10, 0x11, 0x11, 0x88, 0x88, 0xFE,
            0x07, 0x00
        };
        // Fix RIFF size field: total length - 8 = 26 (0x1A), VP8L chunk size = 14 (0x0E)
        bytes[4] = (byte)(bytes.Length - 8);
        bytes[16] = (byte)(bytes.Length - 20);
        File.WriteAllBytes(path, bytes);
        return path;
    }
}
