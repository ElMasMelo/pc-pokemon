using Android.Content;
using Android.Content.PM;
using Android.Database;
using Android.OS;
using PcPokemon.Engine;
using Uri = Android.Net.Uri;

namespace PcPokemon.App;

/// <summary>Cómo recibe un juego cada emulador.</summary>
public enum LaunchKind { View, PathExtra, UriExtra, RetroArch, OwnFolder, OnlyOpen }

/// <param name="Argument">Nombre del dato que lleva el juego; con <see cref="LaunchKind.View"/>, la acción si no es la habitual.</param>
public sealed record Emulator(string Name, string Package, string Activity, LaunchKind Kind, string Argument, string[] Consoles)
{
    /// <summary>My Boy! y My OldBoy! guardan en Android/data sin forma de compartirlo: ninguna otra app puede leer ni escribir ahí.</summary>
    public bool IsClosed => Package.StartsWith("com.fastemulator.", StringComparison.Ordinal);
}

/// <summary>Abre el juego en el emulador elegido. Los datos de cada uno salen de las reglas públicas de ES-DE y del código de cada emulador.</summary>
public static class Launcher
{
    private const string Citra = "org.citra.citra_emu.activities.EmulationActivity", Yuzu = "org.yuzu.yuzu_emu.activities.EmulationActivity", Mupen = "paulscode.android.mupen64plusae.SplashActivity",
        Melon = "me.magnum.melonds.ui.emulator.EmulatorActivity", Retro = "com.retroarch.browser.retroactivity.RetroActivityFuture";
    private static readonly string[] Gb = ["Game Boy", "Game Boy Color"], Gba = ["Game Boy Advance"], Ds = ["Nintendo DS"], N3ds = ["Nintendo 3DS"], N64 = ["Nintendo 64"], Gc = ["GameCube", "Wii"], Switch = ["Switch"],
        Portable = [.. Gb, .. Gba, .. Ds], RetroConsoles = [.. Portable, .. N64];

    private static readonly Emulator[] All =
    [
        new("My OldBoy!", "com.fastemulator.gbc", "com.fastemulator.gbc.EmulatorActivity", LaunchKind.OwnFolder, "", Gb),
        new("My Boy!", "com.fastemulator.gba", "com.fastemulator.gba.EmulatorActivity", LaunchKind.OwnFolder, "", Gba),
        new("Linkboy", "com.pixelrespawn.linkboy", "com.pixelrespawn.linkboy.EmulatorActivity", LaunchKind.View, "", [.. Gb, .. Gba]),
        new("Pizza Boy GBA Pro", "it.dbtecno.pizzaboygbapro", "it.dbtecno.pizzaboygbapro.MainActivity", LaunchKind.UriExtra, "rom_uri", Gba),
        new("Pizza Boy GBA", "it.dbtecno.pizzaboygba", "it.dbtecno.pizzaboygba.MainActivity", LaunchKind.UriExtra, "rom_uri", Gba),
        new("Pizza Boy GBC Pro", "it.dbtecno.pizzaboypro", "it.dbtecno.pizzaboypro.MainActivity", LaunchKind.UriExtra, "rom_uri", Gb),
        new("Pizza Boy GBC", "it.dbtecno.pizzaboy", "it.dbtecno.pizzaboy.MainActivity", LaunchKind.UriExtra, "rom_uri", Gb),
        new("melonDS", "me.magnum.melonds", Melon, LaunchKind.View, "me.magnum.melonds.LAUNCH_ROM", Ds),
        new("melonDS Nightly", "me.magnum.melonds.nightly", Melon, LaunchKind.View, "me.magnum.melonds.LAUNCH_ROM", Ds),
        new("melonDualDS", "me.magnum.melondualds", Melon, LaunchKind.View, "me.magnum.melonds.LAUNCH_ROM", Ds),
        new("DraStic", "com.dsemu.drastic", "com.dsemu.drastic.DraSticActivity", LaunchKind.View, "", Ds),
        new("NooDS", "com.hydra.noods", "com.hydra.noods.FileBrowser", LaunchKind.PathExtra, "LaunchPath", [.. Gba, .. Ds]),
        new("Citra", "org.citra.citra_emu", Citra, LaunchKind.View, "", N3ds),
        new("Citra Canary", "org.citra.citra_emu.canary", Citra, LaunchKind.View, "", N3ds),
        new("Citra MMJ", "org.citra.emu", "org.citra.emu.ui.EmulationActivity", LaunchKind.PathExtra, "GamePath", N3ds),
        new("Azahar", "org.azahar_emu.azahar", Citra, LaunchKind.View, "", N3ds),
        new("Lime3DS", "io.github.lime3ds.android", Citra, LaunchKind.View, "", N3ds),
        new("Mandarine", "io.github.mandarine3ds.mandarine", "io.github.mandarine3ds.mandarine.activities.EmulationActivity", LaunchKind.View, "", N3ds),
        new("M64Plus FZ", "org.mupen64plusae.v3.fzurita", Mupen, LaunchKind.OwnFolder, "", N64),
        new("M64Plus FZ Pro", "org.mupen64plusae.v3.fzurita.pro", Mupen, LaunchKind.OwnFolder, "", N64),
        new("Mupen64Plus AE", "org.mupen64plusae.v3.alpha", Mupen, LaunchKind.OwnFolder, "", N64),
        new("Dolphin", "org.dolphinemu.dolphinemu", "org.dolphinemu.dolphinemu.ui.main.TvMainActivity", LaunchKind.UriExtra, "AutoStartFile", Gc),
        new("Dolphin MMJR", "org.mm.jr", "org.dolphinemu.dolphinemu.ui.main.MainActivity", LaunchKind.UriExtra, "AutoStartFile", Gc),
        new("Dolphin MMJR2", "org.dolphinemu.mmjr", "org.dolphinemu.dolphinemu.ui.main.MainActivity", LaunchKind.UriExtra, "AutoStartFile", Gc),
        new("Eden", "dev.eden.eden_emulator", Yuzu, LaunchKind.View, "", Switch),
        new("Eden Nightly", "dev.eden.eden_emulator.nightly", Yuzu, LaunchKind.View, "", Switch),
        new("Eden Legacy", "dev.legacy.eden_emulator", Yuzu, LaunchKind.View, "", Switch),
        new("Citron", "org.citron.citron_emu", "org.citron.citron_emu.activities.EmulationActivity", LaunchKind.View, "", Switch),
        new("Sudachi", "org.sudachi.sudachi_emu", "org.sudachi.sudachi_emu.activities.EmulationActivity", LaunchKind.View, "", Switch),
        new("yuzu", "org.yuzu.yuzu_emu", Yuzu, LaunchKind.View, "", Switch),
        // Al final: necesita un núcleo descargado por consola, y un emulador dedicado no.
        new("RetroArch", "com.retroarch.aarch64", Retro, LaunchKind.RetroArch, "", RetroConsoles),
        new("RetroArch", "com.retroarch", Retro, LaunchKind.RetroArch, "", RetroConsoles),
        new("Lemuroid", "com.swordfish.lemuroid", "", LaunchKind.OnlyOpen, "", RetroConsoles),
    ];

    public static IEnumerable<string> Packages => All.Select(z => z.Package);

    public static List<Emulator> GetInstalled(string console)
    {
        var manager = Application.Context.PackageManager!;
        return [.. All.Where(z => z.Consoles.Contains(console) && manager.GetLaunchIntentForPackage(z.Package) is not null)];
    }

    private static string Key(GameFile rom) => $"emulator:{rom.Document ?? rom.Path}";

    public static Emulator? GetChosen(GameEntry game) => Prefs.Get(Key(game.Rom!)) is { } package ? GetInstalled(game.Info.Console).Find(z => z.Package == package) : null;

    public static void Choose(GameEntry game, Emulator emulator) => Prefs.Set(Key(game.Rom!), emulator.Package);

    /// <summary>Un emulador para ese juego cuyas partidas sí se pueden leer.</summary>
    public static Emulator? GetOpenAlternative(GameEntry game) => GetInstalled(game.Info.Console).Find(z => z.Kind == LaunchKind.RetroArch);

    /// <summary>Archivo que usará RetroArch con el núcleo que elige esta app; null si aún no creó su carpeta de partidas.</summary>
    // shortcut: supone la carpeta de serie, leer savefile_directory si alguien la cambia (su configuración está en Android/data).
    public static string? GetRetroArchSave(GameEntry game, Emulator emulator)
    {
        var folder = $"{Android.OS.Environment.ExternalStorageDirectory!.AbsolutePath}/Android/media/{emulator.Package}/RetroArch/saves";
        var core = game.Info.Console switch { "Game Boy" or "Game Boy Color" => "Gambatte", "Game Boy Advance" => "mGBA", _ => null };
        return emulator.Kind == LaunchKind.RetroArch && core is not null && Directory.Exists(folder) ? $"{folder}/{core}/{Path.GetFileNameWithoutExtension(game.Rom!.Name)}.srm" : null;
    }

    /// <returns>true si el juego se pidió directamente; false si solo se pudo abrir el emulador.</returns>
    public static bool Launch(Context context, GameEntry game, Emulator emulator)
    {
        if (BuildIntent(game, emulator) is { } intent)
        {
            try
            {
                context.StartActivity(intent);
                return true;
            }
            catch (Exception ex) when (ex is ActivityNotFoundException or Java.Lang.SecurityException) { } // versión del emulador con otra entrada
        }
        context.StartActivity(context.PackageManager!.GetLaunchIntentForPackage(emulator.Package)!);
        return false;
    }

    /// <summary>Estos emuladores solo leen la carpeta que el usuario les autorizó: se busca cuál es, subiendo desde la ROM.</summary>
    private static (Uri Tree, string Inside)? FindOwnFolder(string path, string package)
    {
        const string root = "/storage/emulated/0/", authority = "com.android.externalstorage.documents";
        if (!path.StartsWith(root, StringComparison.Ordinal))
            return null;
        int uid = Application.Context.PackageManager!.GetPackageUid(package, 0);
        var document = path[root.Length..];
        for (int i = document.LastIndexOf('/'); i >= 0; i = i == 0 ? -1 : document.LastIndexOf('/', i - 1))
        {
            var tree = Android.Provider.DocumentsContract.BuildTreeDocumentUri(authority, "primary:" + document[..i]);
            var uri = Android.Provider.DocumentsContract.BuildDocumentUriUsingTree(tree, "primary:" + document)!;
            if (Application.Context.CheckUriPermission(uri, -1, uid, ActivityFlags.GrantReadUriPermission) == Permission.Granted)
                return (tree!, document[(i + 1)..]);
        }
        return null;
    }

    private static Uri? FindInOwnFolder(string path, string package) => FindOwnFolder(path, package) is { } own
        ? Android.Provider.DocumentsContract.BuildDocumentUriUsingTree(own.Tree, $"{Android.Provider.DocumentsContract.GetTreeDocumentId(own.Tree)}/{own.Inside}") : null;

    /// <summary>La versión de Play Store no puede leer rutas normales: solo su carpeta autorizada, escrita como lo hace RetroArch.</summary>
    private static string? GetRetroArchPath(string path, string package) => FindOwnFolder(path, package) is { } own
        ? $"saf://{own.Tree.ToString()!.Replace("%", "%25").Replace("/", "%2F")}/{own.Inside}"
        : Application.Context.PackageManager!.GetPackageInfo(package, PackageInfoFlags.Permissions)!.RequestedPermissions?.Contains(Android.Manifest.Permission.ManageExternalStorage) == true ? path : null;

    /// <summary>La versión de RetroArch de Play Store no abre nada hasta que el usuario le autoriza la carpeta de las ROMs.</summary>
    public static bool NeedsFolder(GameEntry game, Emulator emulator) => emulator.Kind == LaunchKind.RetroArch && game.Rom is { Document: null } rom && GetRetroArchPath(rom.Path, emulator.Package) is null;

    private static Intent? BuildIntent(GameEntry game, Emulator emulator)
    {
        var rom = game.Rom!;
        bool needsPath = emulator.Kind is LaunchKind.PathExtra or LaunchKind.RetroArch;
        if (emulator.Kind == LaunchKind.OnlyOpen || (needsPath && rom.Document is not null))
            return null;
        var uri = rom.Document is null ? RomProvider.GetUri(rom.Path) : Uri.Parse(rom.Document)!;
        var intent = new Intent().SetClassName(emulator.Package, emulator.Activity)!.AddFlags(ActivityFlags.NewTask | ActivityFlags.GrantReadUriPermission);
        switch (emulator.Kind)
        {
            case LaunchKind.OwnFolder:
                if (rom.Document is not null || FindInOwnFolder(rom.Path, emulator.Package) is not { } own)
                    return null;
                intent.SetAction(Intent.ActionView)!.SetData(own)!.SetFlags(ActivityFlags.NewTask | ActivityFlags.ClearTask);
                break;
            case LaunchKind.View:
                intent.SetAction(emulator.Argument.Length == 0 ? Intent.ActionView : emulator.Argument)!.SetDataAndType(uri, "application/octet-stream")!.AddFlags(ActivityFlags.ClearTask | ActivityFlags.ClearTop);
                break;
            case LaunchKind.PathExtra:
                intent.PutExtra(emulator.Argument, rom.Path);
                break;
            case LaunchKind.UriExtra:
                intent.SetAction(Intent.ActionMain)!.PutExtra(emulator.Argument, uri.ToString());
                intent.ClipData = ClipData.NewRawUri("", uri); // el permiso de lectura solo viaja con datos adjuntos
                break;
            case LaunchKind.RetroArch:
                if (GetRetroArchPath(rom.Path, emulator.Package) is not { } content)
                    return null;
                // shortcut: usa el núcleo más común de cada consola, permitir elegirlo si alguien usa otro.
                var core = game.Info.Console switch { "Game Boy Advance" => "mgba", "Nintendo DS" => "melondsds", "Nintendo 64" => "mupen64plus_next_gles3", _ => "gambatte" };
                intent.PutExtra("ROM", content)!.PutExtra("LIBRETRO", $"/data/data/{emulator.Package}/cores/{core}_libretro_android.so")!
                    .PutExtra("CONFIGFILE", $"/storage/emulated/0/Android/data/{emulator.Package}/files/retroarch.cfg");
                break;
        }
        return intent;
    }
}

/// <summary>Presta una ROM al emulador elegido, solo para lectura y solo esa.</summary>
[ContentProvider([Authority], Exported = false, GrantUriPermissions = true)]
public sealed class RomProvider : ContentProvider
{
    private const string Authority = "com.pcpokemon.app.roms";

    public static Uri GetUri(string path) => new Uri.Builder().Scheme("content")!.Authority(Authority)!.Path(path)!.Build()!;

    public override bool OnCreate() => true;
    public override string GetType(Uri uri) => "application/octet-stream";

    public override ParcelFileDescriptor? OpenFile(Uri uri, string mode)
        => mode == "r" ? ParcelFileDescriptor.Open(new Java.IO.File(uri.Path!), ParcelFileMode.ReadOnly) : throw new Java.IO.FileNotFoundException("Solo lectura");

    public override ICursor Query(Uri uri, string[]? projection, string? selection, string[]? selectionArgs, string? sortOrder)
    {
        var file = new FileInfo(uri.Path!);
        var columns = projection ?? ["_display_name", "_size"];
        var cursor = new MatrixCursor(columns);
        var row = cursor.NewRow()!;
        foreach (var column in columns)
            row.Add(column switch { "_display_name" => new Java.Lang.String(file.Name), "_size" => Java.Lang.Long.ValueOf(file.Length), _ => null });
        return cursor;
    }

    public override Uri? Insert(Uri uri, ContentValues? values) => null;
    public override int Delete(Uri uri, string? selection, string[]? selectionArgs) => 0;
    public override int Update(Uri uri, ContentValues? values, string? selection, string[]? selectionArgs) => 0;
}
