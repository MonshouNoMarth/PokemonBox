# Base de datos

El Box es un único archivo SQLite, `pokemonbox.sqlite`, en la carpeta `PokemonBox` de la carpeta de usuario
(Windows: `C:\Users\<usuario>\PokemonBox\`, Linux: `~/PokemonBox/`, macOS: `/Users/<usuario>/PokemonBox/`).
Se puede abrir con cualquier cliente (DB Browser for SQLite, `sqlite3`, DBeaver…) mientras la aplicación está cerrada
o sin operaciones en curso.

El esquema lo crea y lo mantiene `Scripts/BoxDatabase.cs`. La tabla `pokemon` se genera a partir de la lista `Cols`,
que es la fuente única de verdad: si este documento y `Cols` no coinciden, manda el código.

## Tablas

```
saves 1 ──── N pokemon          boxes (nombres de caja)          settings (preferencias)
```

### `saves`

Una fila por partida que ha depositado alguna vez. La identidad de una partida es `(game, ot_name, tid, sid)`.

| Columna | Tipo | Significado |
| --- | --- | --- |
| `id` | INTEGER PK | Identificador. |
| `game` | TEXT | Nombre del juego. |
| `generation` | INTEGER | Generación de la partida. |
| `ot_name`, `tid`, `sid` | TEXT, INTEGER, INTEGER | Entrenador, ID e ID secreto. |
| `path` | TEXT | Ruta del archivo en el último depósito. |
| `last_deposit` | TEXT | Fecha y hora ISO del último depósito. |

### `boxes`

| Columna | Tipo | Significado |
| --- | --- | --- |
| `number` | INTEGER PK | Número de caja, desde 0. |
| `name` | TEXT | Nombre personalizado. Las cajas sin fila se llaman `Caja N`. |

### `settings`

Pares `key` / `value` (ambos TEXT).

| Clave | Valores | Significado |
| --- | --- | --- |
| `language` | `es`, `en`, `fr`, `it`, `de`, `ja`, `ko`, `zh-Hans` | Idioma de los nombres. |
| `sound` | `1`, `0` | Sonido activado. |
| `box_size` | `60` | Marca de la migración a cajas de 60 ranuras (v0.10). |
| `eggs_restored` | `1` | Marca de la corrección única de huevos. |

### `pokemon`

Una fila por Pokémon: 95 columnas. Los arrays siguen el orden PS / Ataque / Defensa / At. Esp. / Def. Esp. / Velocidad.

**Identidad y posición**

| Columna | Tipo | Significado |
| --- | --- | --- |
| `id` | INTEGER PK AUTOINCREMENT | Identificador; crece con el orden de depósito. |
| `save_id` | INTEGER → `saves.id` | Partida desde la que se depositó. |
| `deposited_at` | TEXT | Fecha y hora ISO del depósito. |
| `hash` | TEXT UNIQUE | SHA-256 del binario **original**. Impide guardar dos veces el mismo clon exacto. |
| `source_box`, `source_slot` | INTEGER | Caja y ranura que ocupaba en la partida (`-1` = equipo). |
| `box_pos` | INTEGER UNIQUE | Posición en el Box: `caja × 60 + ranura`. |
| `box_marks` | INTEGER | Marcas del Box, bits 0 a 5 = ● ▲ ■ ♥ ★ ◆. Editable por el usuario. |
| `game_marks` | INTEGER | Marcas que tenía en el juego, con la misma codificación. |

**Binarios**

| Columna | Tipo | Significado |
| --- | --- | --- |
| `data` | BLOB | Binario descifrado actual, normalmente `pk7`. |
| `format`, `generation` | TEXT, INTEGER | Formato de `data` (`pk7`) y su generación. |
| `original_data` | BLOB | Binario tal como se depositó. |
| `original_format`, `original_generation` | TEXT, INTEGER | Formato original (`pk1` … `pk7`). |
| `original_met_location_name` | TEXT | Lugar de encuentro antes de la conversión. |

Para reconstruir el Pokémon exacto con PKHeX:

```csharp
var pk = EntityFormat.GetFromBytes(data, (EntityContext)generation);
var original = EntityFormat.GetFromBytes(original_data, (EntityContext)original_generation);
```

**Datos generales**

| Columna | Tipo | Significado |
| --- | --- | --- |
| `species`, `form`, `species_name` | INTEGER, INTEGER, TEXT | Nº de Pokédex, forma y nombre. |
| `nickname`, `is_nicknamed` | TEXT, INTEGER | Mote. |
| `level`, `exp` | INTEGER | Nivel y experiencia. |
| `nature`, `nature_name` | INTEGER, TEXT | Naturaleza. |
| `ability`, `ability_name` | INTEGER, TEXT | Habilidad. |
| `held_item`, `held_item_name` | INTEGER, TEXT | Objeto equipado. |
| `gender` | INTEGER | 0 macho, 1 hembra, 2 sin género. |
| `is_shiny`, `is_egg` | INTEGER | 1 o 0. |
| `type1`, `type2`, `type1_name`, `type2_name` | INTEGER, INTEGER, TEXT, TEXT | Tipos; `type2_name` vacío si solo tiene uno. |
| `friendship` | INTEGER | Amistad. |
| `hidden_power` | TEXT | Tipo del Poder Oculto. |
| `pokerus` | INTEGER | 0 nunca, 1 infectado, 2 curado. |
| `ribbons`, `ribbon_count` | TEXT, INTEGER | Cintas separadas por comas y su número. |
| `pid`, `encryption_constant` | INTEGER | PID y constante de encriptación. |

**Entrenador y origen**

| Columna | Tipo | Significado |
| --- | --- | --- |
| `ot_name`, `tid`, `sid`, `ot_gender` | TEXT, INTEGER, INTEGER, INTEGER | Entrenador original. |
| `language` | INTEGER | Idioma del Pokémon (id de PKHeX). |
| `origin_version`, `origin_game` | INTEGER, TEXT | Juego de origen. |
| `ball`, `ball_name` | INTEGER, TEXT | Ball. |
| `met_location`, `met_location_name`, `met_level`, `met_date` | INTEGER, TEXT, INTEGER, TEXT | Encuentro (tras la conversión). |
| `egg_location`, `egg_location_name`, `egg_date` | INTEGER, TEXT, TEXT | Huevo. |

**Estadísticas y movimientos**

| Columnas | Tipo | Significado |
| --- | --- | --- |
| `iv_hp`, `iv_atk`, `iv_def`, `iv_spa`, `iv_spd`, `iv_spe` | INTEGER | IVs. |
| `ev_hp`, `ev_atk`, `ev_def`, `ev_spa`, `ev_spd`, `ev_spe` | INTEGER | EVs. |
| `stat_hp`, `stat_atk`, `stat_def`, `stat_spa`, `stat_spd`, `stat_spe` | INTEGER | Estadísticas calculadas. |
| `move1` … `move4`, `move1_name` … `move4_name` | INTEGER, TEXT | Movimientos. |
| `move1_pp` … `move4_pp`, `move1_pp_ups` … `move4_pp_ups` | INTEGER | PP y usos de Más PP. |

**Legalidad**

| Columna | Tipo | Significado |
| --- | --- | --- |
| `is_legal` | INTEGER | Veredicto de PKHeX sobre el Pokémon **original**. |
| `legality_report` | TEXT | Informe de PKHeX; vacío si es legal. |

### Índices

| Índice | Sobre | Para |
| --- | --- | --- |
| `ix_pokemon_species` | `(species, form)` | Ordenar y buscar por especie. |
| `ix_pokemon_save` | `(save_id)` | Filtro por partida. |
| `ux_pokemon_box_pos` | `(box_pos)` único | Garantiza un Pokémon por ranura. |

## Reglas que conviene conocer

- **Todo se convierte a Gen 7.** `data` es `pk7` salvo en los huevos, que se guardan en su formato original porque ningún juego los transfiere y la conversión los eclosionaría.
- **`hash`, `is_legal` y `legality_report` se refieren al original**, no al `pk7` convertido.
- **Las columnas de texto de juego dependen del idioma.** Al cambiar el idioma en la aplicación, `Relocalize()` reescribe nombres de especie, movimientos, objetos, lugares, cintas e informes. No cambian `nickname`, `ot_name`, las fechas ni los formatos.
- **Los valores negativos de `box_pos` son transitorios.** Se usan como aparcamiento durante un intercambio para no romper el índice único; fuera de una transacción no debería haber ninguno.
- **Depósito seguro.** La transacción de SQLite se confirma antes de sustituir el archivo de la partida: un fallo nunca pierde un Pokémon. En la retirada el orden es el inverso (primero la partida), así que un fallo podría duplicar un Pokémon, pero no perderlo.

## Copias de seguridad automáticas

| Archivo | Cuándo se crea |
| --- | --- |
| `<partida>.AAAAMMDD-HHMMSS-mmm.bak` | Antes de cada escritura de una partida (depósito o retirada). |
| `pokemonbox.sqlite.AAAAMMDD-HHMMSS.bak` | Al abrir un Box anterior a la v0.6, antes de convertirlo a Gen 7. |
| `pokemonbox.sqlite.antes-de-ordenar.bak` | Antes de cada «Ordenar cajas». Se sobrescribe cada vez. |

## Migraciones

`Init()` las ejecuta en cada arranque; todas son idempotentes.

1. **Columnas nuevas** (`Upgrade`): compara `Cols` con `pragma_table_info('pokemon')`, añade lo que falte con `ALTER TABLE` y lo rellena reconstruyendo cada Pokémon desde `data`.
2. **Conversión a Gen 7** (bases anteriores a la v0.6): si falta `original_data`, copia el archivo a `.bak`, convierte cada fila y coloca los Pokémon en cajas por orden de depósito. Nunca reescribe `hash`, `source_box`, `source_slot`, `box_marks` ni `box_pos` si ya existían.
3. **Huevos** (`RestoreEggs`, una vez): devuelve a su formato original los huevos convertidos por la v0.6.
4. **Cajas de 60** (una vez): las posiciones no cambian (dos cajas antiguas de 30 forman una nueva) y cada caja nueva hereda el nombre de la primera de su pareja.

## Consultas de ejemplo

```sql
-- Variocolores, por número de Pokédex
SELECT species_name, nickname, level, nature_name, ot_name
FROM pokemon WHERE is_shiny = 1 ORDER BY species;

-- Pokémon por partida
SELECT s.game, s.ot_name, COUNT(*) AS total
FROM pokemon p JOIN saves s ON s.id = p.save_id
GROUP BY s.id ORDER BY total DESC;

-- Pokédex viviente: especies que faltan por debajo de un número
WITH RECURSIVE dex(n) AS (SELECT 1 UNION ALL SELECT n + 1 FROM dex WHERE n < 807)
SELECT n FROM dex WHERE n NOT IN (SELECT species FROM pokemon WHERE is_egg = 0);

-- IVs perfectos
SELECT species_name, nickname, nature_name FROM pokemon
WHERE iv_hp = 31 AND iv_atk = 31 AND iv_def = 31 AND iv_spa = 31 AND iv_spd = 31 AND iv_spe = 31;

-- Pokémon con una marca concreta (♥ = bit 3)
SELECT species_name, nickname FROM pokemon WHERE box_marks & 8 <> 0;

-- Quién conoce un movimiento
SELECT species_name, level FROM pokemon
WHERE 'Surf' IN (move1_name, move2_name, move3_name, move4_name);

-- Ilegales según PKHeX y su motivo
SELECT species_name, ot_name, legality_report FROM pokemon WHERE is_legal = 0;

-- Caja y ranura de cada Pokémon (numeradas desde 1)
SELECT species_name, box_pos / 60 + 1 AS caja, box_pos % 60 + 1 AS ranura FROM pokemon ORDER BY box_pos;

-- Qué había antes de la conversión
SELECT original_format, COUNT(*) FROM pokemon GROUP BY original_format;
```

Consulta el Box en modo lectura. Si modificas filas a mano, respeta el índice único de `box_pos` y no toques `data`, `original_data` ni `hash`.
