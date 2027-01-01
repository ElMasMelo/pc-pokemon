using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Provider;
using PcPokemon.Engine;

namespace PcPokemon.App;

/// <summary>Busca una versión nueva en GitHub, al abrir la app y como mucho una vez por hora, y la instala si el usuario quiere.</summary>
public static class Updater
{
    // Mientras el repositorio sea privado GitHub responde 404 y la app no avisa de nada.
    private const string LatestUrl = "https://api.github.com/repos/ElMasMelo/pc-pokemon/releases/latest";

    private static DateTime _checked; // en memoria: al volver a abrir la app se consulta otra vez

    public static string Installed => Application.Context.PackageManager!.GetPackageInfo(Application.Context.PackageName!, 0)!.VersionName!;

    public static async Task<Release?> CheckAsync()
    {
        if (DateTime.UtcNow - _checked < TimeSpan.FromHours(1))
            return null;
        try
        {
            var release = Release.FindNewer(await Web.Http.GetStringAsync(LatestUrl), Installed);
            _checked = DateTime.UtcNow;
            return release;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException) { return null; }
    }

    public static bool CanInstall(Activity activity)
    {
        if (activity.PackageManager!.CanRequestPackageInstalls())
            return true;
        activity.StartActivity(new Intent(Settings.ActionManageUnknownAppSources, Android.Net.Uri.Parse("package:" + activity.PackageName)));
        return false;
    }

    /// <summary>Android comprueba que la firma sea la misma que la instalada y pide la confirmación final.</summary>
    public static async Task InstallAsync(Release release, Action<int> progress)
    {
        var path = Path.Combine(Application.Context.CacheDir!.AbsolutePath, "actualizacion.apk");
        using (var response = await Web.Http.GetAsync(release.ApkUrl, HttpCompletionOption.ResponseHeadersRead))
        {
            response.EnsureSuccessStatusCode();
            using var input = await response.Content.ReadAsStreamAsync();
            using var output = File.Create(path);
            var buffer = new byte[1 << 16];
            for (int read; (read = await input.ReadAsync(buffer)) > 0;)
            {
                await output.WriteAsync(buffer.AsMemory(0, read));
                progress((int)(output.Length * 100 / Math.Max(1, release.Size)));
            }
        }
        if (new FileInfo(path).Length != release.Size)
            throw new IOException("la descarga quedó incompleta.");

        var installer = Application.Context.PackageManager!.PackageInstaller;
        using var session = installer.OpenSession(installer.CreateSession(new PackageInstaller.SessionParams(PackageInstallMode.FullInstall)));
        using (var target = session.OpenWrite("app", 0, release.Size))
        {
            using (var apk = File.OpenRead(path))
                await apk.CopyToAsync(target);
            session.Fsync(target);
        }
        File.Delete(path);
        var flags = PendingIntentFlags.UpdateCurrent | (OperatingSystem.IsAndroidVersionAtLeast(31) ? PendingIntentFlags.Mutable : 0);
        session.Commit(PendingIntent.GetBroadcast(Application.Context, 0, new Intent(Application.Context, typeof(InstallReceiver)), flags)!.IntentSender);
    }
}

[BroadcastReceiver(Exported = false)]
public sealed class InstallReceiver : BroadcastReceiver
{
    public override void OnReceive(Context? context, Intent? intent)
    {
        var status = (PackageInstallStatus)intent!.GetIntExtra(PackageInstaller.ExtraStatus, (int)PackageInstallStatus.Failure);
#pragma warning disable CA1422 // la variante con tipo falla en Android 13
        if (status == PackageInstallStatus.PendingUserAction && intent.GetParcelableExtra(Intent.ExtraIntent) is Intent confirm)
#pragma warning restore CA1422
            context!.StartActivity(confirm.AddFlags(ActivityFlags.NewTask));
        else if (status is not (PackageInstallStatus.Success or PackageInstallStatus.FailureAborted))
            Toast.MakeText(context, $"No se pudo instalar la actualización: {intent.GetStringExtra(PackageInstaller.ExtraStatusMessage)}", ToastLength.Long)!.Show();
    }
}
