using BiSheng.Latte.Data;
using BiSheng.Latte.Data.Entities;
using BiSheng.Latte.Services;
using BiSheng.Latte.Services.Navigation;
using BiSheng.Latte.Tests.Fixtures;
using BiSheng.Latte.ViewModels;
using Xunit;

namespace BiSheng.Latte.Tests.Navigation;

/// <summary>LocalNoteMerger 与 SelectNoteById：单一读模型合并规则</summary>
[Collection("WpfSta")]
public class NavigationStoreTests : IDisposable
{
    private readonly LatteTestDbFactory _fixture;

    public NavigationStoreTests()
    {
        _fixture = new LatteTestDbFactory();
    }

    public void Dispose() => _fixture.Dispose();

    /// <summary>DB 内容为空时不覆盖 target 非空正文</summary>
    [Fact]
    public void MergeFields_EmptyDbContent_DoesNotOverwriteTarget()
    {
        var target = new LocalNote { Content = "editor-body" };
        var source = new LocalNote { Content = "" };

        LocalNoteMerger.MergeFields(target, source);

        Assert.Equal("editor-body", target.Content);
    }

    /// <summary>新建时无论导航是否立即回查，编辑器都只打开一次，并可立即导出尚未保存的正文。</summary>
    /// <param name="refreshImmediately">为 true 时模拟并列列表立即回查，为 false 时模拟导航延迟刷新。</param>
    [StaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void CreateNote_ImmediateExport_UsesLiveContent(bool refreshImmediately)
    {
        var folder = new LocalFolder
        {
            Name = "测试文件夹"
        };
        _fixture.Db.Folders.Add(folder);
        _fixture.Db.SaveChanges();

        var dbFactory = () => new LocalDbContext();
        var tracker = new LocalChangeTracker(dbFactory);
        var auth = new AuthService();
        var editor = new EditorViewModel(tracker, new NoteRevisionService(dbFactory, new ApiClient(auth), auth), dbFactory);
        var filter = NavigationTestPublisher.CreateFilterState();
        var (readModel, publisher) = NavigationTestPublisher.Create();
        var list = new NoteListViewModel(tracker, dbFactory, publisher, filter, editor: editor);
        var store = new NavigationStore(new FolderTreeViewModel(tracker, dbFactory, publisher, filter), list, editor, filter);
        list.LoadNotes(folder.Id);
        if (refreshImmediately)
        {
            readModel.Changed += update => list.ApplyNavigationDelta(update.Delta.Changes);
        }

        var loadCount = 0;
        store.NoteSwitching += note =>
        {
            loadCount++;
            editor.LoadNote(note);
        };
        LocalNote? notified = null;
        list.NoteCreated += note => notified = note;

        var created = list.CreateNoteInFolder(folder.Id);
        var item = Assert.Single(list.Notes);
        Assert.Equal(1, loadCount);
        Assert.Same(item, list.SelectedNote);
        Assert.Same(item.Note, editor.CurrentNote);
        Assert.Same(item.Note, notified);
        Assert.Same(item.Note, created);

        item.RenameText = "频补测试设计";
        list.CommitRename(item);
        var initialContent = item.Note.Content;
        const string body = "# 频补测试优化设计\n\n刚输入的正文";
        editor.OnContentChanged(body);
        var snapshot = Assert.IsType<LocalNote>(list.CaptureExportSnapshot());
        Assert.Equal(item.Id, snapshot.Id);
        Assert.Equal(item.Title, snapshot.Title);
        Assert.Equal(body, snapshot.Content);
        Assert.Equal(initialContent, item.Note.Content);
        Assert.Equal(initialContent, _fixture.Db.Notes.Find(item.Id)!.Content);

        // 清空也是有效编辑，且后续输入不能改写已经开始导出的快照。
        editor.OnContentChanged(string.Empty);
        Assert.Equal(string.Empty, list.CaptureExportSnapshot()!.Content);
        Assert.Equal(body, snapshot.Content);
        editor.ClearNote();
    }

    /// <summary>SelectNoteById 从 Notes 集合解析，不接受树节点外部引用</summary>
    [StaFact]
    public void SelectNoteById_ResolvesFromNotesCollection()
    {
        var folderId = Guid.NewGuid();
        var noteId = Guid.NewGuid();
        _fixture.Db.Folders.Add(new LocalFolder { Id = folderId, Name = "F" });
        _fixture.Db.Notes.Add(new LocalNote
        {
            Id = noteId,
            FolderId = folderId,
            Title = "N",
            Content = "body"
        });
        _fixture.Db.SaveChanges();

        var tracker = new LocalChangeTracker(() => new LocalDbContext());
        var dbFactory = () => new LocalDbContext();
        var auth = new AuthService();
        var filterState = NavigationTestPublisher.CreateFilterState();
        var (_, publisher) = NavigationTestPublisher.Create();
        var noteList = new NoteListViewModel(tracker, dbFactory, publisher, filterState);
        var store = new NavigationStore(
            new FolderTreeViewModel(tracker, dbFactory, publisher, filterState),
            noteList,
            new EditorViewModel(tracker, new NoteRevisionService(dbFactory, new ApiClient(auth), auth), dbFactory),
            filterState);

        var treeItem = new NoteItemViewModel(_fixture.Db.Notes.Find(noteId)!);

        Assert.True(store.SelectNoteById(noteId, folderId));
        Assert.Same(noteList.Notes.First(n => n.Id == noteId), noteList.SelectedNote);
        Assert.NotSame(treeItem, noteList.SelectedNote);
    }
}
