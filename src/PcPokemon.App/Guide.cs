using Android.Views;
using PcPokemon.Engine;
using PKHeX.Core;
using static PKHeX.Core.GameVersion;

namespace PcPokemon.App;

/// <summary>Consejos para entrenar y traspasar. Los de juegos que tienes salen primero.</summary>
public static class Guide
{
    private sealed record Tip(string Where, GameVersion[] Games, string Text);
    private sealed record Topic(string Title, string Intro, Tip[] Tips);

    private static readonly GameVersion[] Gba = [R, S, E, FR, LG], Sinnoh = [D, P, Pt], Unova = [B, W, B2, W2], Alola = [SN, MN, US, UM], Galar = [SW, SH], Shining = [BD, SP], Paldea = [SL, VL];

    // Precios y lugares contrastados con Bulbapedia (Vitamin, Bottle Cap, Mint) en enero de 2027.
    private static readonly Topic[] Topics =
    [
        new("Subir los EV (Proteína, Hierro…)", "Cada vitamina da 10 EV. El tope es 252 por característica y 510 en total. Hasta Gen 7 una vitamina no pasa de 100 EV por característica: el resto se gana combatiendo. Desde Espada y Escudo llega hasta el máximo.",
        [
            new("Espada y Escudo", Galar, "La mejor opción si tienes la Isla de la Armadura: la máquina del dojo vende 25 por 125 000, a 5 000 cada una. Sin límite de 100 EV."),
            new("Leyendas: Z-A", [ZA], "5 000 cada una en los Centros Pokémon, desde el rango C del Royale. Recuerda que de Z-A ya no se vuelve."),
            new("Escarlata y Púrpura", Paldea, "10 000 cada una en las tiendas de Chansey, desde la tercera medalla."),
            new("Diamante, Perla y Platino", Sinnoh, "9 800 en el centro comercial de Rocavelo, o 1 punto de batalla cada una."),
            new("HeartGold y SoulSilver", [HG, SS], "9 800 en el centro comercial de Trigal, o 1 punto de batalla cada una."),
            new("Negro y Blanco (1 y 2)", Unova, "9 800 en el Centro Comercial Nueve, o 1 punto de batalla en el Metro Batalla."),
            new("Rubí, Zafiro, Esmeralda, Rojo Fuego y Verde Hoja", Gba, "9 800 en el centro comercial de Calagua (Hoenn) o de Azulona (Kanto)."),
            new("X, Y, Rubí Omega y Zafiro Alfa", [X, Y, OR, AS], "El Superentrenamiento sube EV gratis desde la pantalla táctil. También se venden, a 9 800 o 2 puntos de batalla."),
            new("Sol, Luna, Ultrasol y Ultraluna", Alola, "10 000 cada una en el Monte Hokulani."),
        ]),
        new("IV perfectos (chapas)", "Los IV no cambian, pero con una chapa el Entrenamiento extremo hace que una característica cuente como 31. Solo existe desde Gen 7. Una chapa plateada mejora una característica; una dorada, las seis.",
        [
            new("Escarlata y Púrpura", Paldea, "La forma más directa: se compran por 20 000 en las tiendas de Delibird desde la sexta medalla. También salen en teraincursiones de 5 estrellas o más."),
            new("Espada y Escudo", Galar, "25 puntos de batalla en la Torre Batalla, o en incursiones Dinamax de 3 estrellas o más."),
            new("Diamante Brillante y Perla Reluciente", Shining, "25 puntos de batalla en el Parque Batalla."),
            new("Sol, Luna, Ultrasol y Ultraluna", Alola, "Festi Plaza, pescando en la isla de Poni o con 30 victorias en el Árbol de Combate."),
            new("Leyendas: Z-A", [ZA], "Como premio del Royale infinito, después de la historia."),
        ]),
        new("Cambiar el efecto de la naturaleza (mentas)", "La menta cambia qué características sube y baja, pero no la naturaleza original. Solo existen en Switch. Si vuelve a un juego anterior, el efecto se pierde.",
        [
            new("Escarlata y Púrpura", Paldea, "20 000 cada una en las tiendas de Chansey: la que quieras, sin depender de la suerte."),
            new("Espada y Escudo", Galar, "50 puntos de batalla en la Torre Batalla. En la Isla de la Armadura y las Nieves de la Corona aparecen algunas por el suelo."),
            new("Diamante Brillante y Perla Reluciente", Shining, "50 puntos de batalla en el Parque Batalla."),
            new("Leyendas: Arceus", [PLA], "10 000 por cosecha en la granja de Villa Jubileo, pero salen al azar."),
            new("Leyendas: Z-A", [ZA], "Se venden en dos puestos callejeros de Luminalia."),
        ]),
        new("Antes de traspasar", "Lo que conviene saber para no perder nada por el camino.",
        [
            new("Quítale el objeto", [], "Si el objeto no existe en el juego de destino, la app no deja pasar al Pokémon."),
            new("Cuida los movimientos", [], "Para volver a un juego anterior, todos sus movimientos tienen que existir allí y poder aprenderse."),
            new("Gana primero las cintas antiguas", Gba, "Las cintas de Gen 3 y 4 solo se consiguen allí. En «Mis Pokémon», la pestaña Cintas te da el orden."),
            new("No lo subas de nivel todavía", [R, S, E], "La cinta Ganador de la Torre Batalla exige que no pase del nivel 50."),
            new("Puedes volver", [], "La app anota cómo era cada Pokémon antes de subir. Si en el juego anterior sigue siendo legal, puede regresar, y las cintas que ganó en el nuevo vuelven cuando suba otra vez."),
            new("De Game Boy", [RD, BU, GN, YW, GD, SI, C], "La ruta oficial salta de Game Boy a Sol y Luna. Pasarlo por GBA también se puede, pero quedará marcado como ilegal para siempre."),
            new("Z-A va al final", [ZA], "Lo que entra en Leyendas: Z-A ya no sale hacia ningún juego anterior."),
        ]),
    ];

    public static void Show(FrameLayout root)
    {
        var context = root.Context!;
        var list = new LinearLayout(context) { Orientation = Orientation.Vertical };
        list.AddView(Ui.Text(context, "Guía de entrenamiento y traspasos", 21, Ui.Ink, Ui.Pixel));
        foreach (var topic in Topics)
        {
            var button = Ui.Button(context, topic.Title, Casing.App.Case, Android.Graphics.Color.White, () => { Dialogs.Close(root); Show(root, topic); });
            button.SetPadding(Ui.Dp(12), Ui.Dp(8), Ui.Dp(12), Ui.Dp(8));
            var p = Ui.Size(Ui.Match, Ui.Wrap);
            p.TopMargin = Ui.Dp(10);
            list.AddView(button, p);
        }
        Dialogs.Show(root, list, ("Cerrar", null));
    }

    private static void Show(FrameLayout root, Topic topic)
    {
        var context = root.Context!;
        var owned = Scanner.Library.Select(z => z.Version).ToHashSet();
        bool Have(Tip tip) => tip.Games.Any(z => owned.Any(o => o == z || o.Contains(z)));
        var list = new LinearLayout(context) { Orientation = Orientation.Vertical };
        list.AddView(Ui.Text(context, topic.Title, 21, Ui.Ink, Ui.Pixel));
        Add(topic.Intro, Ui.Body, Ui.Ink, 6);
        foreach (var tip in topic.Tips.OrderByDescending(Have))
        {
            Add(Have(tip) ? $"{tip.Where} (lo tienes)" : tip.Where, Ui.BodyBold, Have(tip) ? Casing.App.Case : Ui.Ink, 14);
            Add(tip.Text, Ui.Body, Ui.Ink, 2);
        }
        Dialogs.Show(root, list, ("Cerrar", null), ("Otros temas", () => Show(root)));

        void Add(string text, Android.Graphics.Typeface face, Android.Graphics.Color color, int top)
        {
            var view = Ui.Text(context, text, 16, color, face);
            view.SetLineSpacing(0, 1.15f);
            view.SetPadding(0, Ui.Dp(top), 0, 0);
            list.AddView(view);
        }
    }
}
