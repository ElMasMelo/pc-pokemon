using Android.Content;
using Android.Provider;
using PcPokemon.Engine;
using Uri = Android.Net.Uri;

namespace PcPokemon.App;

/// <param name="Path">Ruta legible; en documentos incluye las carpetas por las que se llegó.</param>
/// <param name="Document">URI del documento, o null si es un archivo normal.</param>
/// <param name="Parent">Identificador de la carpeta del documento.</param>
public sealed record GameFile(string Path, string Name, long Size, long Modified, string? Document, string? Parent = null) : ISaveSource
{
    public DateTime Date => Document is null ? new DateTime(Modified, DateTimeKind.Utc).ToLocalTime() : DateTimeOffset.FromUnixTimeMilliseconds(Modified).LocalDateTime;

    public Stream OpenRead() => Document is null
        ? File.OpenRead(Path)
        : Application.Context.ContentResolver!.OpenInputStream(Uri.Parse(Document)!) ?? throw new IOException($"No se pudo abrir {Name}.");

    public byte[] Read()
    {
        using var stream = OpenRead();
        using var result = new MemoryStream();
        stream.CopyTo(result);
        return result.ToArray();
    }

    public void Write(byte[] data)
    {
        // Se escribe sobre el mismo archivo: el emulador puede tener permisos propios sobre él.
        using var stream = Document is null
            ? new FileStream(Path, FileMode.Create, FileAccess.Write)
            : Application.Context.ContentResolver!.OpenOutputStream(Uri.Parse(Document)!, "wt") ?? throw new IOException($"No se pudo escribir {Name}.");
        stream.Write(data);
        stream.Flush();
    }
}

public static class FileWalker
{
    private const int MaxDepth = 14;

    public static IEnumerable<GameFile> WalkStorage(CancellationToken token)
    {
        var roots = new List<string> { Android.OS.Environment.ExternalStorageDirectory!.AbsolutePath };
        // Tarjetas SD: /storage/XXXX-XXXX/Android/data/<app>/files
        foreach (var dir in Application.Context.GetExternalFilesDirs(null) ?? [])
        {
            var index = dir?.AbsolutePath.IndexOf("/Android/data", StringComparison.Ordinal) ?? -1;
            if (index > 0 && !roots.Contains(dir!.AbsolutePath[..index]))
                roots.Add(dir.AbsolutePath[..index]);
        }

        // "Android" se salta entera; algunos emuladores, como RetroArch, guardan en su carpeta de medios.
        roots.AddRange([.. roots.SelectMany(z => Launcher.Packages.Select(p => $"{z}/Android/media/{p}")).Where(Directory.Exists)]);

        var pending = new Stack<(string Path, int Depth)>(roots.Select(z => (z, 0)));
        while (pending.TryPop(out var dir) && !token.IsCancellationRequested)
        {
            FileSystemInfo[] items;
            try { items = new DirectoryInfo(dir.Path).GetFileSystemInfos(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }

            foreach (var item in items)
            {
                if (item is FileInfo file)
                    yield return Describe(file);
                else if (dir.Depth < MaxDepth && !IsSkipped(item, dir.Depth))
                    pending.Push((item.FullName, dir.Depth + 1));
            }
        }
    }

    private static GameFile Describe(FileInfo file) => new(file.FullName, file.Name, file.Length, file.LastWriteTimeUtc.Ticks, null);

    /// <summary>Solo los archivos que están junto a este, sin entrar en subcarpetas.</summary>
    public static IEnumerable<GameFile> ListSiblings(GameFile file)
    {
        try
        {
            return file.Document is null ? [.. new DirectoryInfo(Path.GetDirectoryName(file.Path)!).EnumerateFiles().Select(Describe)]
                : ListDocuments(Uri.Parse(file.Document)!, file.Parent!, Path.GetDirectoryName(file.Path)!).Files;
        }
        catch (Exception ex) when (ex is Java.Lang.Exception or IOException or UnauthorizedAccessException) { return []; }
    }

    private static bool IsSkipped(FileSystemInfo dir, int depth) => dir.Name.StartsWith('.')
        || (depth == 0 && dir.Name is "Android" or "DCIM") || dir.FullName == Vault.Folder;

    public static IEnumerable<GameFile> WalkTree(Uri tree, CancellationToken token)
    {
        var pending = new Stack<(string Id, string Path, int Depth)>();
        pending.Push((DocumentsContract.GetTreeDocumentId(tree)!, "/" + tree.Authority, 0));
        while (pending.TryPop(out var dir) && !token.IsCancellationRequested)
        {
            List<GameFile> files;
            List<(string Id, string Path)> folders;
            try { (files, folders) = ListDocuments(tree, dir.Id, dir.Path); }
            catch (Exception ex) when (ex is Java.Lang.Exception or IOException) { continue; } // carpeta retirada por el emulador
            foreach (var folder in folders.Where(_ => dir.Depth < MaxDepth))
                pending.Push((folder.Id, folder.Path, dir.Depth + 1));
            foreach (var file in files)
                yield return file;
        }
    }

    private static (List<GameFile> Files, List<(string Id, string Path)> Folders) ListDocuments(Uri tree, string parent, string parentPath)
    {
        var files = new List<GameFile>();
        var folders = new List<(string, string)>();
        string[] columns = ["document_id", "_display_name", "mime_type", "_size", "last_modified"];
        using var cursor = Application.Context.ContentResolver!.Query(DocumentsContract.BuildChildDocumentsUriUsingTree(tree, parent)!, columns, null, null, null);
        while (cursor?.MoveToNext() == true)
        {
            string id = cursor.GetString(0)!, name = cursor.GetString(1) ?? "", path = $"{parentPath}/{name}";
            if (cursor.GetString(2) == DocumentsContract.Document.MimeTypeDir)
                folders.Add((id, path));
            else
                files.Add(new GameFile(path, name, cursor.GetLong(3), cursor.GetLong(4), DocumentsContract.BuildDocumentUriUsingTree(tree, id)!.ToString(), parent));
        }
        return (files, folders);
    }
}

/// <summary>Lo que la app guarda en Documentos para que sobreviva si se desinstala.</summary>
public static class Vault
{
    public static readonly string Folder = Path.Combine(Android.OS.Environment.GetExternalStoragePublicDirectory(Android.OS.Environment.DirectoryDocuments)!.AbsolutePath, "PcPokemon");
    public static readonly History History = new(Path.Combine(Folder, "Backups"));

    public static SavedFile Describe(GameFile file, string title) => new(title, file.Path, file.Name, file.Document, "");
    public static GameFile Open(SavedFile file) => new(file.Path, file.Name, 0, 0, file.Document);

    public static Bank OpenBank()
    {
        var folder = Path.Combine(Folder, "Banco");
        if (Prefs.Get("bank-key") is { } key)
        {
            Bank.Key = Convert.FromBase64String(key);
            return Bank.Open(folder);
        }
        // Al actualizar desde una versión sin sello, lo que ya había en el banco es de confianza.
        var info = Application.Context.PackageManager!.GetPackageInfo(Application.Context.PackageName!, 0)!;
        var bank = Bank.Open(folder, adopt: info.FirstInstallTime != info.LastUpdateTime);
        Prefs.Set("bank-key", Convert.ToBase64String(Bank.Key));
        return bank;
    }
}
