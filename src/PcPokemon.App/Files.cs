using Android.Content;
using Android.Provider;
using PcPokemon.Engine;
using Uri = Android.Net.Uri;

namespace PcPokemon.App;

/// <param name="Path">Ruta legible; en documentos incluye las carpetas por las que se llegó.</param>
/// <param name="Document">URI del documento, o null si es un archivo normal.</param>
public sealed record GameFile(string Path, string Name, long Size, long Modified, string? Document) : ISaveSource
{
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
                    yield return new GameFile(file.FullName, file.Name, file.Length, file.LastWriteTimeUtc.Ticks, null);
                else if (dir.Depth < MaxDepth && !IsSkipped(item, dir.Depth))
                    pending.Push((item.FullName, dir.Depth + 1));
            }
        }
    }

    private static bool IsSkipped(FileSystemInfo dir, int depth) => dir.Name.StartsWith('.')
        || (depth == 0 && dir.Name is "Android" or "DCIM") || dir.FullName == Path.GetDirectoryName(Backups.Folder);

    public static IEnumerable<GameFile> WalkTree(Uri tree, CancellationToken token)
    {
        var resolver = Application.Context.ContentResolver!;
        string[] columns = ["document_id", "_display_name", "mime_type", "_size", "last_modified"];
        var pending = new Stack<(string Id, string Path, int Depth)>();
        pending.Push((DocumentsContract.GetTreeDocumentId(tree)!, "/" + tree.Authority, 0));
        while (pending.TryPop(out var dir) && !token.IsCancellationRequested)
        {
            var found = new List<GameFile>();
            try
            {
                using var cursor = resolver.Query(DocumentsContract.BuildChildDocumentsUriUsingTree(tree, dir.Id)!, columns, null, null, null);
                while (cursor?.MoveToNext() == true)
                {
                    string id = cursor.GetString(0)!, name = cursor.GetString(1) ?? "", path = $"{dir.Path}/{name}";
                    if (cursor.GetString(2) != DocumentsContract.Document.MimeTypeDir)
                        found.Add(new GameFile(path, name, cursor.GetLong(3), cursor.GetLong(4), DocumentsContract.BuildDocumentUriUsingTree(tree, id)!.ToString()));
                    else if (dir.Depth < MaxDepth)
                        pending.Push((id, path, dir.Depth + 1));
                }
            }
            catch (Exception ex) when (ex is Java.Lang.Exception or IOException) { continue; } // carpeta retirada por el emulador
            foreach (var file in found)
                yield return file;
        }
    }
}

public static class Backups
{
    public static readonly string Folder = Path.Combine(Android.OS.Environment.GetExternalStoragePublicDirectory(Android.OS.Environment.DirectoryDocuments)!.AbsolutePath, "PcPokemon", "Backups");

    /// <summary>Junto a cada copia se anota de dónde salió, para poder devolverla a su sitio.</summary>
    public static void Save(GameFile file, string title, byte[] data)
    {
        Directory.CreateDirectory(Folder);
        var name = Path.Combine(Folder, $"{DateTime.Now:yyyy-MM-dd HH-mm-ss-fff} {string.Concat(title.Split(Path.GetInvalidFileNameChars()))}");
        File.WriteAllBytes(name + ".bak", data);
        File.WriteAllLines(name + ".txt", [title, file.Path, file.Name, file.Document ?? ""]);
        if (new FileInfo(name + ".bak").Length != data.Length)
            throw new IOException("La copia de seguridad quedó incompleta.");
    }

    /// <summary>Copias que se conservan de cada partida: la anterior al último cambio y una más por si el fallo se nota tarde.</summary>
    private const int Keep = 2;

    /// <summary>Se llama solo cuando el cambio ya se escribió y se comprobó.</summary>
    public static void Prune(GameFile file)
    {
        foreach (var old in List().Where(z => z.Target.Path == file.Path && z.Target.Document == file.Document).Skip(Keep))
        {
            File.Delete(old.BackupPath);
            File.Delete(Path.ChangeExtension(old.BackupPath, ".txt"));
        }
    }

    public static IReadOnlyList<(string Label, string BackupPath, GameFile Target)> List()
    {
        if (!Directory.Exists(Folder))
            return [];
        var result = new List<(string, string, GameFile)>();
        foreach (var path in Directory.GetFiles(Folder, "*.bak").OrderDescending())
        {
            var note = Path.ChangeExtension(path, ".txt");
            if (!File.Exists(note) || File.ReadAllLines(note) is not { Length: >= 4 } lines)
                continue;
            var date = File.GetLastWriteTime(path);
            result.Add(($"{lines[0]}\n{date:d MMM yyyy, HH:mm}", path, new GameFile(lines[1], lines[2], 0, 0, lines[3].Length == 0 ? null : lines[3])));
        }
        return result;
    }

    public static void Restore(string backupPath, string title, GameFile target)
    {
        var data = File.ReadAllBytes(backupPath);
        Save(target, title, target.Read()); // lo que hay ahora también se puede recuperar
        target.Write(data);
        if (!target.Read().AsSpan().SequenceEqual(data))
            throw new IOException("La partida no se escribió completa.");
        Prune(target);
    }
}
