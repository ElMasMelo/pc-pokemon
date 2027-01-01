# PC Pokémon

App de Android que encuentra tus juegos de Pokémon, los abre en tu emulador y te deja mover e intercambiar Pokémon entre tus propias partidas.

- **Biblioteca**: detecta ROMs y partidas, con portada. «Jugar» abre el emulador que elijas la primera vez.
- **Partidas guardadas**: importa las de tu PC (desde Drive, el teléfono o por cable), las adapta al emulador que usas y las carga en su juego. También guarda copias y las descarga con el formato y el nombre que espera un emulador de PC.
- **Nube sin registro**: las partidas van a un solo `.zip` que creas en tu propio Drive, OneDrive u otro servicio con el selector de Android. La app no ve tu cuenta ni tus otros archivos.
- **Mis Pokémon**: busca en todas tus partidas y en el banco, dice qué especies te faltan y dónde aparecen, y cuáles pueden evolucionar por intercambio.
- **Plan de Pokédex**: elige un juego y cada especie que le falta dice la vía más corta: evolucionar uno que tienes, traerlo de otra partida o capturarlo.
- **Rutas de cintas**: elige un Pokémon y te muestra los juegos en orden de salida, uno por tarjeta; al tocarla se despliegan sus cintas y cómo conseguir cada una. Para los de Game Boy puedes elegir todos los juegos o solo los pasos oficiales; o elige el objetivo y te dice cuáles de los tuyos pueden reunir más. Con «Seguir esta ruta», la biblioteca te recuerda el próximo paso.
- **Nivel 50 temporal**: al pasar un Pokémon puedes marcar que entre a nivel 50 (o al mínimo con el que siga siendo legal) para los retos que lo exigen. Al sacarlo con la app recupera su nivel y los movimientos que dejó en espera. Nunca sube a nadie, y el banco guarda siempre el nivel real.
- **Diario** de cada Pokémon con los viajes que hizo desde la versión 1.6, y **parejas de crianza** de la misma partida con los movimientos huevo que heredaría la cría.
- **Shiny Dex**, y **progreso y logros** de cada partida: medallas, Liga, Pokédex y unos 25 logros propios que se calculan leyendo la partida, sin escribir en ella.
- **Guía** de EV, IV, mentas y traspasos, con los juegos que tienes primero.
- **PC**: muestra las cajas, el equipo y una ficha tipo Pokédex con los lugares donde aparece cada especie.
- **Traspaso e intercambio** entre dos partidas, con evolución por intercambio y aviso cuando no existe ruta oficial.
- **Mover varios** Pokémon a la vez, o una caja entera.
- **Devolver a un juego anterior**: solo si el Pokémon sigue siendo legal allí con lo que tiene ahora. La app guarda en privado el original de cada Pokémon que convierte; si ese registro no existe (se movió con una versión vieja o se reinstaló la app), deduce el encuentro a partir de su juego, entrenador y PID. Las cintas que ganó en el juego nuevo se recuperan al subir otra vez.
- **Banco**: guarda Pokémon fuera de los juegos con «Pasar al banco», desde la PC de cualquier juego o desde «Mis Pokémon», los descarga como archivo y los vuelve a importar. Cada archivo lleva un sello propio de la instalación: en otro teléfono, o si reinstalas la app, solo se aceptan los que PKHeX da por legales.
- **Sin editor**: no se pueden crear ni modificar Pokémon.

Antes de cada cambio guarda una copia de las partidas. «Deshacer cambios» las devuelve todas juntas, también el banco, para que ningún Pokémon se duplique ni se pierda.

La biblioteca se abre con los últimos juegos encontrados y solo revisa sus carpetas. Si falta alguno, busca en todo el teléfono; también puedes pedirlo con el botón de buscar.

«Guardar mis datos» lleva a un archivo el origen de cada Pokémon, su nivel real si está a nivel 50 temporal, su diario y tus rutas, para recuperarlos en otro teléfono. No incluye el banco ni su clave.

## Emuladores

| Consola | Emulador probado | Partidas |
| --- | --- | --- |
| GB, GBC | RetroArch (Gambatte) | automático |
| GBA | RetroArch (mGBA) | automático |
| GBA | My Boy! | no se pueden leer: Android cierra su carpeta a otras apps. Solo se le pueden preparar partidas para importar |
| DS | melonDS | automático |
| 3DS | Citra | automático |
| N64 | M64Plus FZ | poner sus datos en una carpeta externa |
| GameCube | Dolphin | «Conectar carpeta» |
| Switch | Eden | «Conectar carpeta» |

Con un Adreno 710, Eden se cierra con el controlador de Qualcomm: hay que instalar uno de Turnip en sus ajustes.

## Traer partidas del PC

En «Partidas guardadas», pulsa «Importar archivo». Por cable, también puedes copiarlas a `Documentos/PcPokemon/Partidas` y aparecen en la lista.

| Consola | Archivo del PC |
| --- | --- |
| GB, GBC, GBA | `.sav` o `.srm`, también con los datos de reloj que añade VisualBoyAdvance |
| DS | `.sav` de melonDS o `.dsv` de DeSmuME |
| 3DS | `main`, de la carpeta de datos guardados del juego |
| N64 | `.fla`, `.sra` o el `.srm` de RetroArch |
| GameCube | `.gci`, de la misma región que tu juego |
| Switch | `main`, o `SaveData.bin` en Diamante Brillante y Perla Reluciente |

Los estados rápidos no son partidas y no se pueden importar. Si el juego nunca se abrió en el emulador, ábrelo una vez antes para que cree su carpeta.

## Compilar

Necesitas .NET 10 con la carga de trabajo `android`, el SDK de Android y un JDK 21 en `~/android-sdk` y `~/android-jdk`.

```sh
dotnet test tests/PcPokemon.Tests
./build.sh Release
```

La clave de firma va en `firma/` y no está en el repositorio. Sin ella la APK no sirve para actualizar una instalación existente.

## Publicar una versión

Sube `ApplicationVersion` y `ApplicationDisplayVersion` en `src/PcPokemon.App/PcPokemon.App.csproj`, compila y crea una release `vX.Y` con la APK adjunta. La app la detecta sola al abrirse, pero solo si el repositorio es público.

## Créditos y licencia

GPLv3. Usa [PKHeX.Core](https://github.com/kwsch/PKHeX) y sus sprites, datos y gritos de [PokeAPI](https://pokeapi.co) y portadas de [libretro-thumbnails](https://github.com/libretro-thumbnails). No incluye ROMs ni partidas. Proyecto de aficionados sin relación con Nintendo, Game Freak ni The Pokémon Company.
