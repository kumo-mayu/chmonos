namespace Chmonos.App.ViewModels;

/// <summary>
/// 「BOOTHに無い商品」を未確定のファイルを通さずに作るときの小窓。
/// 名前・画像・ファイルとフォルダを聞く。ファイルは付けなくても作れる。
/// 新しく名付ける欄なので候補は付けない（screen-and-wording の例外）。商品は同じ名前を許すので、同じ名前を断らない
/// </summary>
public sealed class LocalItemNameDialogViewModel : ViewModelBase
{
    // 長さの上限は置かない。未確定の「BOOTHに無い商品として登録する」の名前の欄も置いておらず、入口によって切り方を変えないため
    private string _name = string.Empty;

    public string Name
    {
        get => _name;
        set
        {
            if (SetField(ref _name, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(CanCommit));
                OnPropertyChanged(nameof(CommitHint));
            }
        }
    }

    public bool CanCommit => _name.Trim().Length > 0;

    /// <summary>押せないときの理由（確定ボタンの吹き出し）。押せるときは空。</summary>
    public string CommitHint => CanCommit ? string.Empty : "商品名を入れると押せます。";

    // ---- 画像（ユーザ「画像を入れられるUIである必要がある。機能は未確定画面のlocalアイテム登録と同等」）----
    // 作りは未確定の「BOOTHに無い商品として登録する」（ResolveViewModel.LocalImages）と揃える。登録するまでは場所だけを持ち、読むのは登録の後

    /// <summary>添える画像（選んだ順）。</summary>
    public System.Collections.ObjectModel.ObservableCollection<LocalImageRow> LocalImages { get; } = [];

    public bool HasLocalImages => LocalImages.Count > 0;

    public string LocalImagesText => $"画像 {LocalImages.Count} 枚を一緒に追加します。";

    public RelayCommand ChooseLocalImagesCommand => _chooseLocalImagesCommand ??= new RelayCommand(ChooseLocalImages);

    public RelayCommand RemoveLocalImageCommand => _removeLocalImageCommand ??= new RelayCommand(
        parameter =>
        {
            if (parameter is LocalImageRow row)
            {
                LocalImages.Remove(row);
                NotifyLocalImages();
            }
        },
        parameter => parameter is LocalImageRow);

    private RelayCommand? _chooseLocalImagesCommand;
    private RelayCommand? _removeLocalImageCommand;

    private void ChooseLocalImages()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "この商品に追加する画像を選ぶ",
            Filter = "画像 (*.png;*.jpg;*.jpeg;*.webp;*.gif;*.bmp)|*.png;*.jpg;*.jpeg;*.webp;*.gif;*.bmp",
            Multiselect = true,
        };

        if (dialog.ShowDialog() == true)
        {
            AddLocalImages(dialog.FileNames);
        }
    }

    /// <summary>画像を添える（選んだ・落とした）。画像でない物と、既に添えた物は飛ばす。</summary>
    public void AddLocalImages(IEnumerable<string> paths)
    {
        foreach (var path in paths.Where(Core.Services.DropRouting.LooksLikeImage))
        {
            if (!LocalImages.Any(row => string.Equals(row.Path, path, StringComparison.OrdinalIgnoreCase)))
            {
                LocalImages.Add(new LocalImageRow(path));
            }
        }

        NotifyLocalImages();
    }

    private void NotifyLocalImages()
    {
        OnPropertyChanged(nameof(HasLocalImages));
        OnPropertyChanged(nameof(LocalImagesText));
    }

    // ---- ファイル・フォルダ（ユーザ「BOOTHに無い商品を登録する画面はファイルを入れられるべきでしょう。DDできるようにした方が良いかも。」・フォルダも受ける）----
    // 登録するまでは場所だけを持つ。付けるのは商品を作った後で、商品ページのファイルの「追加…」と同じ命令（AttachFile）、フォルダは RegisterFolder を通す

    /// <summary>付けるファイルとフォルダ（選んだ順）。</summary>
    public System.Collections.ObjectModel.ObservableCollection<LocalAttachRow> LocalFiles { get; } = [];

    public bool HasLocalFiles => LocalFiles.Count > 0;

    /// <summary>件数の文。フォルダがあるときは、登録すると中が取り込みの対象から外れる事も言う（未確定の「フォルダを登録」の確かめの窓と同じ事）。</summary>
    public string LocalFilesText
    {
        get
        {
            var files = LocalFiles.Count(row => !row.IsFolder);
            var folders = LocalFiles.Count - files;
            var counts = string.Join("・", new[]
            {
                files > 0 ? $"ファイル {files} 件" : null,
                folders > 0 ? $"フォルダ {folders} 件" : null,
            }.OfType<string>());
            return folders > 0
                ? $"{counts}を一緒に追加します。フォルダの中は、以降の取り込みと未特定の対象から外れます。"
                : $"{counts}を一緒に追加します。";
        }
    }

    /// <summary>付けるファイルの場所。</summary>
    public IReadOnlyList<string> FilePaths => [.. LocalFiles.Where(row => !row.IsFolder).Select(row => row.Path)];

    /// <summary>付けるフォルダの場所。</summary>
    public IReadOnlyList<string> FolderPaths => [.. LocalFiles.Where(row => row.IsFolder).Select(row => row.Path)];

    public RelayCommand ChooseLocalFilesCommand => _chooseLocalFilesCommand ??= new RelayCommand(ChooseLocalFiles);

    public RelayCommand ChooseLocalFoldersCommand => _chooseLocalFoldersCommand ??= new RelayCommand(ChooseLocalFolders);

    public RelayCommand RemoveLocalFileCommand => _removeLocalFileCommand ??= new RelayCommand(
        parameter =>
        {
            if (parameter is LocalAttachRow row)
            {
                LocalFiles.Remove(row);
                NotifyLocalFiles();
            }
        },
        parameter => parameter is LocalAttachRow);

    private RelayCommand? _chooseLocalFilesCommand;
    private RelayCommand? _chooseLocalFoldersCommand;
    private RelayCommand? _removeLocalFileCommand;

    // 種類で絞らない（商品ページのファイルの「追加…」と同じ。人が商品を指して足すので取り込みの拡張子の線で絞らない。ユーザ判断）
    private void ChooseLocalFiles()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "この商品に追加するファイルを選ぶ",
            Filter = "すべてのファイル|*.*",
            Multiselect = true,
        };

        if (dialog.ShowDialog() == true)
        {
            AddLocalFiles(dialog.FileNames, isFolder: false);
        }
    }

    private void ChooseLocalFolders()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "この商品に追加するフォルダを選ぶ",
            Multiselect = true,
        };

        if (dialog.ShowDialog() == true)
        {
            AddLocalFiles(dialog.FolderNames, isFolder: true);
        }
    }

    /// <summary>
    /// ファイルかフォルダを付ける物に足す（選んだ物）。**選んだ物は画像でもファイルとして付ける**（商品ページのファイルの「追加…」と同じ。
    /// BOOTH の配布物に画像が入っていることがあるので、画像をファイルとして付ける道を残す）。既に足した物は飛ばす
    /// </summary>
    public void AddLocalFiles(IEnumerable<string> paths, bool isFolder)
    {
        foreach (var path in paths)
        {
            AddLocalFile(path, isFolder);
        }

        NotifyLocalFiles();
    }

    /// <summary>
    /// 窓に落とした物を振り分ける。フォルダはフォルダとして、画像は画像の欄へ、ほかのファイルはファイルの欄へ。
    /// 在るかを先にフォルダで見る（名前が .png で終わるフォルダを画像にしない）。どちらでもない（消えた）物は飛ばす
    /// </summary>
    public void AddDroppedPaths(IEnumerable<string> paths, Func<string, bool>? isFolder = null, Func<string, bool>? isFile = null)
    {
        isFolder ??= System.IO.Directory.Exists;
        isFile ??= System.IO.File.Exists;
        var images = new List<string>();
        foreach (var path in paths)
        {
            if (isFolder(path))
            {
                AddLocalFile(path, isFolder: true);
            }
            else if (!isFile(path))
            {
                continue;
            }
            else if (Core.Services.DropRouting.LooksLikeImage(path))
            {
                images.Add(path);
            }
            else
            {
                AddLocalFile(path, isFolder: false);
            }
        }

        NotifyLocalFiles();
        AddLocalImages(images);
    }

    private void AddLocalFile(string path, bool isFolder)
    {
        if (!LocalFiles.Any(row => string.Equals(row.Path, path, StringComparison.OrdinalIgnoreCase)))
        {
            LocalFiles.Add(new LocalAttachRow(path, isFolder));
        }
    }

    private void NotifyLocalFiles()
    {
        OnPropertyChanged(nameof(HasLocalFiles));
        OnPropertyChanged(nameof(LocalFilesText));
    }

    /// <summary>試験の差し替え口。窓を出すと答える人がいないので止まる（<see cref="ModificationNameDialogViewModel.Intercept"/> と同じ）</summary>
    internal static Func<LocalItemNameDialogViewModel, bool>? Intercept { get; set; }

    /// <summary>窓を出して聞く。確定したら true（名前は <see cref="Name"/>）。</summary>
    public static bool Ask(LocalItemNameDialogViewModel model)
        => Intercept is { } intercept
            ? intercept(model)
            : new Views.LocalItemNameDialog(model).ShowDialog() == true;
}

/// <summary>「BOOTHに無い商品を登録」の窓で付けるファイルかフォルダの1行。</summary>
public sealed record LocalAttachRow(string Path, bool IsFolder)
{
    /// <summary>行に出す名前（フォルダは末尾の区切りを除いた最後の名前）。</summary>
    public string Name => System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(Path)) is { Length: > 0 } name ? name : Path;
}
