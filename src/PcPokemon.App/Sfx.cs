using Android.Media;
using PKHeX.Core;

namespace PcPokemon.App;

/// <summary>Efectos propios al estilo Game Boy y gritos de PokeAPI, que se descargan una sola vez.</summary>
public static class Sfx
{
    private static readonly SoundPool Pool = new SoundPool.Builder().SetMaxStreams(4)!
        .SetAudioAttributes(new AudioAttributes.Builder().SetUsage(AudioUsageKind.Game)!.SetContentType(AudioContentType.Sonification)!.Build()!)!.Build()!;
    private static readonly Dictionary<string, int> Ids = Application.Context.Assets!.List("sfx")!
        .ToDictionary(z => System.IO.Path.GetFileNameWithoutExtension(z), z => Pool.Load(Application.Context.Assets!.OpenFd("sfx/" + z), 1));
    private static readonly string CryFolder = Directory.CreateDirectory(System.IO.Path.Combine(Application.Context.FilesDir!.AbsolutePath, "cries")).FullName;
    private static MediaPlayer? _cry;
    private static int _lastCry;

    public static bool Muted
    {
        get => Prefs.Get("muted") == "1";
        set => Prefs.Set("muted", value ? "1" : null);
    }

    public static void Play(string name)
    {
        if (!Muted)
            Pool.Play(Ids[name], 0.7f, 0.7f, 1, 0, 1);
    }

    public static async void Cry(PKM pk)
    {
        if (Muted || pk.IsEgg)
            return;
        int request = ++_lastCry;
        // Hasta Gen 5 los gritos eran los sintetizados originales.
        var set = pk.Format <= 5 ? "legacy" : "latest";
        var path = System.IO.Path.Combine(CryFolder, $"{set}{pk.Species}.ogg");
        if (!await Web.DownloadAsync($"https://raw.githubusercontent.com/PokeAPI/cries/main/cries/pokemon/{set}/{pk.Species}.ogg", path) || request != _lastCry)
            return;
        try
        {
            _cry?.Release();
            var player = _cry = new MediaPlayer();
            player.SetDataSource(path);
            player.SetVolume(0.6f, 0.6f);
            player.Prepare();
            player.Start();
        }
        catch (Java.Lang.Exception) { File.Delete(path); } // archivo dañado: se vuelve a bajar la próxima vez
        catch (IOException) { }
    }
}

public static class Prefs
{
    private static readonly Android.Content.ISharedPreferences Store = Application.Context.GetSharedPreferences("app", Android.Content.FileCreationMode.Private)!;
    public static string? Get(string key) => Store.GetString(key, null);
    public static void Set(string key, string? value) => Store.Edit()!.PutString(key, value)!.Apply();
    public static Dictionary<string, string> GetMarks() => Store.All!.Keys.Where(PcPokemon.Engine.AppData.IsMark).ToDictionary(z => z, z => Get(z)!);
}

public static class Web
{
    public static readonly HttpClient Http = CreateClient();
    private static readonly HashSet<string> Failed = []; // sin conexión o inexistente: se reintenta al volver a abrir la app

    private static HttpClient CreateClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("PcPokemon");
        return http;
    }

    /// <returns>true si el archivo ya estaba o se descargó.</returns>
    public static async Task<bool> DownloadAsync(string url, string path)
    {
        if (File.Exists(path))
            return true;
        if (Failed.Contains(url))
            return false;
        try
        {
            var data = await Http.GetByteArrayAsync(url);
            var temp = $"{path}.{Guid.NewGuid():N}.tmp";
            await File.WriteAllBytesAsync(temp, data);
            File.Move(temp, path, true);
            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            Failed.Add(url);
            return false;
        }
    }
}
