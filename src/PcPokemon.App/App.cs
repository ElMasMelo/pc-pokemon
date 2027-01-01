using Android.App;
using Android.Runtime;
using PKHeX.Core;

namespace PcPokemon.App;

[Application]
public class App(IntPtr handle, JniHandleOwnership ownership) : Application(handle, ownership)
{
    public override void OnCreate()
    {
        base.OnCreate();
        LocalizeUtil.InitializeStrings("es");
        GameInfo.CurrentLanguage = "es";
        // La app nunca debe inventar datos: solo conversiones oficiales; las clásicas las decide TransferRules.
        EntityConverter.AllowIncompatibleConversion = EntityCompatibilitySetting.DisallowIncompatible;
        PcPokemon.Engine.Passport.Folder = System.IO.Path.Combine(FilesDir!.AbsolutePath, "pasaportes");
        PcPokemon.Engine.Diary.Path = System.IO.Path.Combine(FilesDir.AbsolutePath, "diario.jsonl");
        PcPokemon.Engine.LevelLoan.Path = System.IO.Path.Combine(FilesDir.AbsolutePath, "niveles.json");
    }
}
