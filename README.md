# PC Pokémon

App de Android que encuentra tus juegos de Pokémon, los abre en tu emulador y te deja mover e intercambiar Pokémon entre tus propias partidas.

- **Biblioteca**: detecta ROMs y partidas, con portada. «Jugar» abre el emulador que elijas la primera vez.
- **PC**: muestra las cajas, el equipo y una ficha tipo Pokédex con los lugares donde aparece cada especie.
- **Traspaso e intercambio** entre dos partidas, con evolución por intercambio y aviso cuando no existe ruta oficial.
- **Banco**: guarda Pokémon fuera de los juegos, los descarga como archivo y los vuelve a importar.
- **Sin editor**: no se pueden crear ni modificar Pokémon.

Antes de cada cambio guarda una copia de la partida y conserva las 2 últimas.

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
