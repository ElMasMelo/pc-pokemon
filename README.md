# PC Pokémon

App de Android que encuentra tus juegos de Pokémon, los abre en tu emulador y te deja mover e intercambiar Pokémon entre tus propias partidas.

- **Biblioteca**: detecta ROMs y partidas, con portada. «Jugar» abre el emulador que elijas la primera vez.
- **Mis Pokémon**: busca en todas tus partidas y en el banco, dice qué especies te faltan y dónde aparecen, y cuáles pueden evolucionar por intercambio.
- **PC**: muestra las cajas, el equipo y una ficha tipo Pokédex con los lugares donde aparece cada especie.
- **Traspaso e intercambio** entre dos partidas, con evolución por intercambio y aviso cuando no existe ruta oficial.
- **Mover varios** Pokémon a la vez, o una caja entera.
- **Devolver a un juego anterior**: solo si el Pokémon sigue siendo legal allí. La app guarda en privado el original de cada Pokémon que convierte; ese registro se pierde al desinstalarla.
- **Banco**: guarda Pokémon fuera de los juegos, los descarga como archivo y los vuelve a importar. Cada archivo lleva un sello propio de la instalación: en otro teléfono, o si reinstalas la app, solo se aceptan los que PKHeX da por legales.
- **Sin editor**: no se pueden crear ni modificar Pokémon.

Antes de cada cambio guarda una copia de las partidas. «Deshacer cambios» las devuelve todas juntas, también el banco, para que ningún Pokémon se duplique ni se pierda.

La biblioteca se abre con los últimos juegos encontrados y solo revisa sus carpetas. Si falta alguno, busca en todo el teléfono; también puedes pedirlo con el botón de buscar.

## Emuladores

| Consola | Emulador probado | Partidas |
| --- | --- | --- |
| GB, GBC | RetroArch (Gambatte) | automático |
| GBA | My Boy! | automático |
| DS | melonDS | automático |
| 3DS | Citra | automático |
| N64 | M64Plus FZ | poner sus datos en una carpeta externa |
| GameCube | Dolphin | «Conectar carpeta» |
| Switch | Eden | «Conectar carpeta» |

Con un Adreno 710, Eden se cierra con el controlador de Qualcomm: hay que instalar uno de Turnip en sus ajustes.

## Compilar

Necesitas .NET 10 con la carga de trabajo `android`, el SDK de Android y un JDK 21 en `~/android-sdk` y `~/android-jdk`.

```sh
dotnet test tests/PcPokemon.Tests
./build.sh Release
```

La clave de firma va en `firma/` y no está en el repositorio. Sin ella la APK no sirve para actualizar una instalación existente.

## Publicar una versión

Sube `ApplicationVersion` y `ApplicationDisplayVersion` en `src/PcPokemon.App/PcPokemon.App.csproj`, compila y crea una release `vX.Y` con la APK adjunta. La app la detecta sola, pero solo si el repositorio es público.

## Créditos y licencia

GPLv3. Usa [PKHeX.Core](https://github.com/kwsch/PKHeX) y sus sprites, datos y gritos de [PokeAPI](https://pokeapi.co) y portadas de [libretro-thumbnails](https://github.com/libretro-thumbnails). No incluye ROMs ni partidas. Proyecto de aficionados sin relación con Nintendo, Game Freak ni The Pokémon Company.
