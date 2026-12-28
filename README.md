# Pokémon Box

**Godot 4.8 (.NET) · C# 14 · PKHeX.Core · SQLite**

Visor de cajas para partidas de los juegos principales de **Gen 1 a Gen 7**, con depósito a una base de datos
SQLite unificada (el «Box»), al estilo de Pokémon Box de GameCube. Versión actual: **v0.10**.

![Ventana principal](docs/img/principal.png)

## Qué hace

- Abre partidas (`.sav`, `.dsv`, `main`…) y muestra el equipo y las cajas del PC con los sprites de PKHeX.
- **Deposita** Pokémon en el Box: salen de la partida, se convierten a Gen 7 (`pk7`) y se guardan en SQLite junto con su binario original.
- El Box tiene **cajas reales de 60 ranuras** con nombre, mover, arrastrar, marcar, liberar, ordenar y selección múltiple.
- **Busca y filtra** por especie, mote, EO, partida de origen, variocolor, marcas y legalidad según PKHeX.
- **Retira** Pokémon del Box a una partida de Gen 7 abierta.
- **Estadísticas** del Box y nombres en ocho idiomas.
- **Actualizar paquetes** (opcional): busca versiones estables nuevas de `PKHeX.Core` y `Microsoft.Data.Sqlite` y las aplica al proyecto.
- Cada Pokémon queda en una tabla con más de 90 columnas consultables con cualquier cliente SQLite.

## Documentación

| Documento | Contenido |
| --- | --- |
| [Manual de usuario](docs/MANUAL-USUARIO.md) | Instalación, uso paso a paso, copias de seguridad y problemas frecuentes. |
| [Manual de desarrollo](docs/MANUAL-DESARROLLO.md) | Entorno, compilación, arquitectura, flujos de datos y recetas para ampliar el proyecto. |
| [Referencia de scripts](docs/REFERENCIA-SCRIPTS.md) | Mapa del código: cada script con sus tipos, campos y métodos. |
| [Base de datos](docs/BASE-DE-DATOS.md) | Esquema completo de `pokemonbox.sqlite`, migraciones y consultas de ejemplo. |
| [Pruebas](docs/PRUEBAS.md) | Qué se ha comprobado ejecutándolo, con qué resultados y qué queda sin probar. |
| [Roadmap](docs/ROADMAP.md) | Estado actual, historial de versiones, limitaciones conocidas e ideas futuras. |

## Requisitos

- Godot Engine 4.8.0, edición **.NET**
- .NET SDK 10
- Conexión a Internet la primera vez (NuGet descarga `PKHeX.Core` 26.12.2 y `Microsoft.Data.Sqlite` 10.0.16)

## Puesta en marcha

1. Clona el repositorio: `git clone https://github.com/MonshouNoMarth/PokemonBox.git`
2. Ábrelo en Godot con *Importar* → `project.godot`. La primera vez Godot importa unos 2.270 sprites; tarda unos segundos.
3. Pulsa *Compilar* (icono del martillo) y después *Ejecutar* (F5).

Desde la terminal también se puede abrir una partida directamente: `godot --path . -- /ruta/a/la/partida.sav`.

## Uso en un minuto

1. **Abrir partida…** o arrastra el archivo a la ventana.
2. Haz clic en los Pokémon que quieras y pulsa **Depositar selección** (o **Depositar caja** / **Depositar todo**).
3. En el panel derecho, haz clic en un Pokémon del Box para ver sus **Datos**, **Marcar**lo, **Mover**lo, **Retirar**lo o **Liberar**lo.

> **Importante:** depositar quita los Pokémon de la partida y la guarda. Antes de sobrescribirla se crea una copia
> `archivo.AAAAMMDD-HHMMSS-mmm.bak` en la misma carpeta. El detalle está en el [manual de usuario](docs/MANUAL-USUARIO.md).

## Dónde está el Box

`pokemonbox.sqlite` se guarda en la carpeta `PokemonBox` de tu carpeta de usuario
(Windows: `C:\Users\<usuario>\PokemonBox\`, Linux: `~/PokemonBox/`, macOS: `/Users/<usuario>/PokemonBox/`).
El botón **Carpeta del Box** la abre.

```sql
SELECT species_name, nickname, level, nature_name, ot_name
FROM pokemon WHERE is_shiny = 1 ORDER BY species;
```

## Estructura del proyecto

| Archivo | Función |
| --- | --- |
| `Scripts/SaveService.cs` | Todo lo que toca PKHeX.Core: cargar la partida, leer cajas, convertir a Gen 7, vaciar ranuras y escribir el SAV. |
| `Scripts/BoxDatabase.cs` | SQLite: esquema, migraciones, depósito en una sola transacción, cajas, filtros y estadísticas. |
| `Scripts/Main.cs` | Interfaz completa, construida por código; el trabajo pesado va en `Task.Run`. |
| `Scripts/Effects.cs` | Sonidos sintetizados y animaciones (tweens). |
| `Scripts/PackageUpdater.cs` | Opción «Actualizar paquetes»: busca versiones estables nuevas en NuGet y las escribe en el `.csproj`. |
| `Main.tscn` | Escena mínima: un `Control` a pantalla completa con `Main.cs`. |
| `Sprites/pokemon/` | Sprites de caja de PKHeX (`b_<especie>[-forma][s].png`). |
| `Tests/` | Pruebas diferenciales, de reglas y fuzzing (proyecto aparte, `dotnet test Tests`). |
| `docs/` | Documentación. |

## Créditos y licencia

PKHeX.Core y los sprites de `Sprites/pokemon` proceden de [PKHeX](https://github.com/kwsch/PKHeX) (GPLv3).
Este proyecto se distribuye bajo la misma licencia; el texto completo está en [`LICENSE-GPL3`](LICENSE-GPL3).

Pokémon es una marca de Nintendo, Creatures Inc. y GAME FREAK inc. Este proyecto no está afiliado a ellas.
