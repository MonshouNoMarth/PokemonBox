# Referencia de scripts

Mapa del código de Pokémon Box v0.10: cada script con sus tipos, campos y métodos.
Todo vive en el espacio de nombres `PokemonBox` y en la carpeta `Scripts/`.

| Script | Líneas | Tipos que define | Depende de |
| --- | --- | --- | --- |
| [`SaveService.cs`](#saveservicecs) | ~400 | `Mon` (record), `PendingSave`, `SaveService` | PKHeX.Core |
| [`BoxDatabase.cs`](#boxdatabasecs) | ~550 | `BoxFilter` (record), `BoxDatabase` | Microsoft.Data.Sqlite, `SaveService` |
| [`Main.cs`](#maincs) | ~970 | `Main` (`Control`) | Godot, `SaveService`, `BoxDatabase`, `Effects` |
| [`Effects.cs`](#effectscs) | ~90 | `Effects` (`Node`) | Godot |
| [`PackageUpdater.cs`](#packageupdatercs) | ~110 | `PackageUpdater` (estática), `Update` (record) | Godot, nuget.org, `dotnet` |

```
Main (UI, hilo principal)
 ├── SaveService  ── PKHeX.Core ── archivo de partida
 ├── BoxDatabase  ── SQLite ────── pokemonbox.sqlite
 │     └── usa SaveService (FromBlob, ToLatest, PrepareRemoval, PrepareWithdraw)
 └── Effects (sonido y animaciones)
```

Regla de capas: solo `SaveService` conoce PKHeX, solo `BoxDatabase` conoce SQLite y solo `Main` y `Effects` conocen Godot.
El tipo `Mon` es el único dato que cruza entre las tres.

---

## SaveService.cs

### `record Mon`

Instantánea plana e inmutable de un Pokémon, lista para la interfaz y para la base de datos.
Los arrays de estadísticas siguen siempre el orden **PS / Ataque / Defensa / At. Esp. / Def. Esp. / Velocidad**.

**Parámetros del constructor (posicionales)**

| Campo | Tipo | Significado |
| --- | --- | --- |
| `Hash` | `string` | SHA-256 (hexadecimal) del binario descifrado. Es la identidad del Pokémon en el Box. |
| `Generation` | `int` | Generación del formato del binario (`pk.Format`), no la de origen. |
| `Format` | `string` | Extensión PKHeX: `pk1` … `pk7`. |
| `Data` | `byte[]` | Binario completo descifrado, en formato de almacenamiento. |
| `Box`, `Slot` | `int` | Posición en la partida o en la vista del Box. `Box = -1` es el equipo. |
| `Locked` | `bool` | No se puede depositar ni retirar: datos dañados, ranura protegida o último miembro del equipo. |
| `Species`, `Form` | `int` | Nº de Pokédex nacional y forma. |
| `SpeciesName`, `Nickname`, `IsNicknamed` | `string`, `string`, `bool` | Nombre de especie (en el idioma activo) y mote. |
| `Level`, `Exp` | `int`, `long` | Nivel actual y experiencia. |
| `Nature`, `NatureName` | `int`, `string` | Naturaleza. Nombre vacío en Gen 1 y 2. |
| `Ability`, `AbilityName` | `int`, `string` | Habilidad. Nombre vacío en Gen 1 y 2. |
| `Item`, `ItemName` | `int`, `string` | Objeto equipado. Nombre vacío si no lleva. |
| `Gender` | `int` | 0 macho, 1 hembra, 2 sin género. |
| `Shiny`, `Egg` | `bool` | Variocolor y huevo. |
| `Ball` | `int` | Id de la Ball. |
| `OtName`, `Tid`, `Sid`, `OtGender` | `string`, `int`, `int`, `int` | Entrenador original, ID (16 bits), ID secreto y sexo (1 = mujer). |
| `Language` | `int` | Idioma del Pokémon (id de PKHeX). |
| `IVs`, `EVs` | `int[6]` | IVs (DVs en Gen 1 y 2) y EVs (experiencia base en Gen 1 y 2). |
| `Moves`, `MoveNames` | `int[4]`, `string[4]` | Movimientos. Nombre vacío en ranuras sin movimiento. |
| `OriginVersion`, `OriginGame` | `int`, `string` | Juego de origen (`GameVersion`) y su nombre. |
| `MetLocation`, `MetLocationName`, `MetLevel` | `int`, `string`, `int` | Lugar y nivel de encuentro. |
| `Friendship` | `int` | Amistad actual. |
| `Pid`, `EncryptionConstant` | `long` | PID y constante de encriptación. |
| `Sprite` | `string` | Nombre del archivo de sprite sin extensión (`b_25`, `b_6-1s`…). |
| `Stats` | `int[6]` | Estadísticas calculadas. |
| `BallName`, `MetDate` | `string` | Nombre de la Ball y fecha de encuentro (`yyyy-MM-dd` o vacío). |
| `EggLocation`, `EggLocationName`, `EggDate` | `int`, `string`, `string` | Datos del huevo. |
| `HiddenPower` | `string` | Tipo del Poder Oculto (vacío en Gen 1). |
| `Pokerus` | `int` | 0 nunca, 1 infectado, 2 curado. |
| `PP`, `PPUps` | `int[4]` | PP actuales y usos de Más PP. |
| `Ribbons`, `RibbonCount` | `string`, `int` | Cintas separadas por comas y su número. |
| `GameMarks` | `int` | Marcas del juego como máscara de bits (● ▲ ■ ♥ ★ ◆ = bits 0 a 5). |
| `Legal`, `LegalityReport` | `bool`, `string` | Veredicto de `LegalityAnalysis` y su informe (vacío si es legal). |

**Propiedades `init` (se rellenan al pasar por el Box)**

| Campo | Tipo | Significado |
| --- | --- | --- |
| `Id` | `long` | Id de fila en el Box. 0 mientras sigue en una partida. |
| `Marks` | `int` | Marcas del Box. Empieza siendo `GameMarks` y se edita en el Box. |
| `Pos` | `int` | Posición fija en el Box: `caja × BoxDatabase.PageSize + ranura`. |
| `OriginalFormat`, `OriginalGeneration`, `OriginalData` | `string`, `int`, `byte[]` | Lo que era el Pokémon antes de convertirlo a Gen 7. |
| `OriginalMet` | `string` | Lugar de encuentro antes de la conversión. |
| `Type1`, `Type2`, `Type1Name`, `Type2Name` | `int`, `int`, `string`, `string` | Tipos. `Type2Name` vacío si solo tiene uno. |

### `class PendingSave : IDisposable`

Versión nueva de una partida, ya escrita y verificada junto a la original con su `.bak`, a la espera de sustituirla.

| Método | Qué hace |
| --- | --- |
| `Commit()` | Comprueba que nadie ha modificado la partida y la sustituye de forma atómica. |
| `Dispose()` | Borra el temporal y, si no se llegó a llamar a `Commit`, también el `.bak`. |

### `class SaveService`

Envuelve un `SaveFile` de PKHeX. Se crea solo con `Load`.

**Campos y propiedades**

| Miembro | Tipo | Significado |
| --- | --- | --- |
| `PartyBox` | `const int = -1` | Número de «caja» que representa al equipo. |
| `Languages` | `static string[]` | Códigos admitidos: `es`, `en`, `fr`, `it`, `de`, `ja`, `ko`, `zh-Hans`. |
| `Language` | `static string` | Idioma de todos los nombres de juego. Al asignarlo recarga las cadenas de PKHeX. |
| `Str` | `private static GameStrings` | Cadenas de PKHeX del idioma activo. |
| `Sav` | `SaveFile` | Partida cargada. |
| `Path` | `string` | Ruta del archivo. |
| `Game` | `string` | Nombre del juego de la partida. |
| `BoxCount`, `SlotCount` | `int` | Cajas del PC y ranuras por caja (normalmente 20 en Gen 1 y 2, 30 después). |
| `CanReceive` | `bool` | `true` si es una partida de Gen 7 (las únicas que aceptan retiradas). |

**Métodos de instancia**

| Método | Devuelve | Qué hace |
| --- | --- | --- |
| `BoxName(int box)` | `string` | Nombre de la caja; `Equipo` para `PartyBox` y `Caja N` si el juego no guarda nombres. |
| `ReadBox(int box)` | `Mon?[]` | Lee una caja (o el equipo). Las ranuras vacías son `null`. |
| `Depositable(IEnumerable<Mon>)` | `List<Mon>` | Quita lo que no puede salir: ranuras bloqueadas y, si se eligió todo el equipo, su primer miembro. |
| `ReadAll()` | `List<Mon>` | Todos los Pokémon de las cajas del PC (sin el equipo). |
| `PrepareRemoval(IReadOnlyCollection<Mon>)` | `PendingSave` | Comprueba que cada ranura contiene exactamente el Pokémon indicado, las vacía en una copia releída del disco y deja preparada la sustitución. |
| `PrepareWithdraw(IReadOnlyList<Mon>, int startBox)` | `(List<Mon> Placed, PendingSave? Pending)` | Coloca `pk7` en los huecos libres desde `startBox`. Descarta lo dañado, lo que no existe en ese juego o no cabe. |
| `Reopen()` *(privado)* | `(SaveFile, byte[])` | Relee la partida del disco para editarla; falla si ya no es la que se abrió. |
| `Stage(SaveFile, byte[], int)` *(privado)* | `PendingSave` | Serializa, vuelve a leer el resultado, comprueba checksums y número de Pokémon, y escribe el `.bak` y el temporal. |
| `WriteNew(string, ReadOnlySpan<byte>)` *(privado)* | `void` | Crea un archivo que no puede existir antes, con los permisos de la partida y volcado a disco. |

**Métodos estáticos**

| Método | Devuelve | Qué hace |
| --- | --- | --- |
| `Load(string path)` | `SaveService` | Carga una partida principal de Gen 1 a 7. Lanza excepciones con mensaje en español si no existe, no se reconoce o no está admitida. |
| `FromBlob(byte[] data, int generation, int box = 0, int slot = 0)` | `Mon` | Reconstruye un `Mon` a partir del binario guardado en la base de datos. |
| `Damaged(int box, int slot)` | `Mon` | Sustituto bloqueado de un Pokémon ilegible, para que no oculte el resto de su caja. |
| `Clean(string text)` | `string` | Quita caracteres de control, bidireccionales e invisibles de los nombres. |
| `ToLatest(Mon m)` | `Mon` | Convierte a `pk7` por la cadena de transferencia de PKHeX. Conserva hash, legalidad, marcas e id del original y rellena los campos `Original*`. Los huevos, lo que ya es `pk7` y lo que PKHeX no sabe transferir se guardan sin convertir. |
| `FromBytes(ReadOnlySpan<byte>, int generation)` *(privado)* | `PKM?` | Lee un binario guardado como la generación indicada, sin que PKHeX adivine el formato ni intente descifrarlo. |
| `Transfer(PKM)` *(privado)* | `PKM?` | Transferencia de PKHeX a `PK7`. Devuelve `null` si no hay ruta, falla o el resultado es otra especie. |
| `Describe(PKM pk, int box, int slot, bool locked)` | `Mon` | Núcleo del script: traduce un `PKM` de PKHeX a un `Mon`, con nombres, estadísticas, cintas, legalidad y hash. |
| `Date(DateOnly?)` *(privado)* | `string` | Fecha como `yyyy-MM-dd` o cadena vacía. |
| `GameMarks(PKM)` *(privado)* | `int` | Marcas del juego como máscara de bits; corrige el orden distinto de Gen 3. |
| `Name(ReadOnlySpan<string>, int)` *(privado)* | `string` | Acceso seguro a una lista de nombres (vacío si el índice no existe). |
| `GameName(GameVersion)` *(privado)* | `string` | Nombre del juego; trata los grupos que una partida no puede distinguir (`RBY`, `GSC`, `DP`…). |
| `SpriteName(PKM)` *(privado)* | `string` | Nombre del sprite según las reglas de PKHeX.Drawing: forma, hembra (`f`), variocolor (`s`), huevo (`b_egg`). |

---

## BoxDatabase.cs

### `record BoxFilter`

Filtro de la vista del Box. `BoxFilter.None` (todos los valores por defecto) significa «mostrar las cajas reales».

| Campo | Tipo | Significado |
| --- | --- | --- |
| `Text` | `string` | Texto buscado en especie, mote o EO. |
| `SaveId` | `long` | Id de la partida de origen; 0 = todas. |
| `ShinyOnly` | `bool` | Solo variocolores. |
| `Sort` | `int` | 0 orden de depósito, 1 nº de Pokédex, 2 nivel, 3 nombre. |
| `MarkedOnly` | `bool` | Solo Pokémon con alguna marca. |
| `Legality` | `int` | 0 todos, 1 solo legales, 2 solo ilegales. |

### `class BoxDatabase(string path)`

Almacén SQLite unificado. Abre **una conexión por operación**, así que se puede llamar desde cualquier hilo.

**Campos y constantes**

| Miembro | Tipo | Significado |
| --- | --- | --- |
| `PageSize` | `const int = 60` | Ranuras por caja del Box. |
| `Path` | `string` | Ruta del archivo SQLite. |
| `Cols` | `private static (Name, Type, Get)[]` | **Fuente única** de la tabla `pokemon`: nombre de columna, tipo SQL y cómo se obtiene de un `Mon`. `CREATE`, `INSERT` y las migraciones se generan de esta lista. |
| `Keep` | `private static string[]` | Columnas que una migración nunca reescribe: `hash`, `source_box`, `source_slot`, `box_marks`, `box_pos`. |
| `Orders` | `static string[]` | Etiquetas de los criterios de «Ordenar cajas». El índice es el argumento de `Reorder`. |
| `RowCols` | `private const string` | Columnas que se leen para reconstruir un `Mon`. |
| `SortSql` | `private static string[]` | `ORDER BY` de cada valor de `BoxFilter.Sort`. |
| `Where` | `private const string` | Cláusula `WHERE` parametrizada común a `Count` y `Page`. |

**Ciclo de vida y migraciones**

| Método | Devuelve | Qué hace |
| --- | --- | --- |
| `Init()` | `void` | Comprueba la integridad del archivo (`Verify`), crea tablas e índices si faltan, ejecuta las migraciones y crea el índice único de `box_pos`. Se llama una vez al arrancar. |
| `Verify(SqliteConnection)` *(privado, estático)* | `void` | Rechaza un archivo dañado sin tocarlo. Si solo falla un índice, lo reconstruye a partir de las filas. |
| `Open()` *(privado)* | `SqliteConnection` | Abre una conexión nueva y protegida: sin triggers ni vistas, esquema no fiable, modo defensivo y valores de 16 MB como máximo. |
| `Backup(string target)` *(privado)* | `void` | Copia coherente de la base con la API de copia de SQLite. |
| `Upgrade(SqliteConnection)` *(privado)* | `void` | Añade las columnas que falten y las rellena desde el binario. Si la base es anterior a la v0.6, la copia a `.bak` y convierte todo a Gen 7. |
| `Rewrite(con, tx, cols, rows)` *(privado, estático)* | `void` | Sobrescribe las columnas indicadas de las filas indicadas con valores de cada `Mon`. |
| `RestoreEggs(SqliteConnection)` *(privado)* | `void` | Corrección única: devuelve a su formato original los huevos que la v0.6 eclosionó al convertirlos. |
| `SqlType(string)` *(privado, estático)* | `SqliteType` | Traduce el tipo de `Cols` al tipo de parámetro de SQLite. |

**Depósito y retirada**

| Método | Devuelve | Qué hace |
| --- | --- | --- |
| `Deposit(SaveService save, IReadOnlyList<Mon> mons, int startPos = 0)` | `(int Added, int Clones, int FirstPos)` | Inserta todo en **una sola transacción** con un comando preparado, coloca cada Pokémon en el primer hueco desde `startPos` y después vacía la partida. Los clones exactos (`hash` repetido) no se insertan. |
| `Withdraw(SaveService save, IReadOnlyList<Mon> mons, int startBox)` | `(int Moved, int Rejected)` | Camino de vuelta para Gen 7: escribe los Pokémon en la partida y los borra del Box. |

**Edición del Box**

| Método | Devuelve | Qué hace |
| --- | --- | --- |
| `Release(IEnumerable<long> ids)` | `void` | Borra Pokémon del Box de forma definitiva. |
| `SetMarks(IEnumerable<(long Id, int Marks)>)` | `void` | Guarda las marcas (`box_marks`). |
| `RenameBox(int number, string name)` | `void` | Cambia el nombre de una caja; vacío restaura `Caja N`. |
| `Move(long id, int targetPos)` | `void` | Mueve un Pokémon a una posición; si está ocupada, se intercambian. |
| `MoveMany(IReadOnlyList<long> ids, int startPos)` | `void` | Mueve varios, en orden, a los huecos libres desde una posición. |
| `Reorder(int order)` | `void` | Recoloca todo el Box sin huecos según `Orders`. Copia antes el archivo a `.antes-de-ordenar.bak`. |
| `Relocalize()` | `void` | Reescribe todas las columnas de texto de juego en el idioma de `SaveService.Language`. |
| `Execute(string sql, IEnumerable<(long Id, object Value)>)` *(privado)* | `void` | Ejecuta una sentencia con parámetros `$id` y `$v` por cada fila, en una transacción. |

**Lectura**

| Método | Devuelve | Qué hace |
| --- | --- | --- |
| `BoxCount()` | `int` | Número de cajas: todas las usadas más una vacía al final. |
| `Box(int number)` | `(string Name, Mon?[] Mons)` | Una caja real: nombre y sus 60 ranuras con cada Pokémon en su sitio. |
| `Count(BoxFilter? filter = null)` | `int` | Cuántos Pokémon cumplen el filtro. |
| `Page(int page, BoxFilter? filter = null)` | `Mon?[]` | Una página de 60 resultados filtrados y ordenados. |
| `Saves()` | `List<(long Id, string Label)>` | Partidas que han depositado alguna vez, para el filtro de partida. |
| `Stats()` | `List<(string Title, List<(string Label, int Count)> Rows)>` | Desgloses de la ventana de estadísticas. |
| `Read(SqliteDataReader, int box, int slot)` *(privado, estático)* | `Mon` | Reconstruye un `Mon` desde una fila leída con `RowCols`. |
| `Bind(SqliteCommand, BoxFilter)` *(privado, estático)* | `void` | Asigna los parámetros de `Where`. |

**Preferencias**

| Método | Devuelve | Qué hace |
| --- | --- | --- |
| `Setting(string key, string fallback)` | `string` | Lee una preferencia de la tabla `settings`. |
| `SetSetting(string key, string value)` | `void` | Guarda una preferencia. |

---

## Main.cs

### `class Main : Control`

Toda la interfaz, construida por código en `BuildUi()`. Tres columnas: partida (izquierda), ficha (centro) y Box (derecha).
`Main.tscn` solo contiene el nodo raíz con este script.

**Constantes**

| Miembro | Valor | Significado |
| --- | --- | --- |
| `Slots` | `BoxDatabase.PageSize` (60) | Ranuras de la rejilla del Box (10 × 6). |
| `SaveSlots` | 30 | Ranuras de la rejilla de la partida (6 × 5; 5 × 4 en Gen 1 y 2). |
| `SlotSize`, `SlotGap` | 56, 2 | Tamaño y separación de cada ranura en píxeles. |
| `Bg`, `Surface`, `Raised`, `Line`, `Ink`, `Muted`, `Accent` | `Color` | Paleta. Cambiar estas siete constantes cambia toda la aplicación. |
| `BoxDir` | `<carpeta de usuario>/PokemonBox` | Carpeta del Box. |
| `MarkSymbols` | `"●▲■♥★◆"` | Símbolos de las marcas, en orden de bit. |

**Estado**

| Campo | Tipo | Significado |
| --- | --- | --- |
| `_db` | `BoxDatabase` | El Box. |
| `_save` | `SaveService?` | Partida abierta, o `null`. |
| `_saveBox`, `_boxPage` | `int` | Caja visible de la partida (-1 = equipo) y caja o página visible del Box. |
| `_saveMons`, `_boxMons` | `Mon?[]` | Contenido de las dos rejillas visibles. |
| `_selected` | `Dictionary<(int Box, int Slot), Mon>` | Selección en la partida; se conserva al cambiar de caja. |
| `_boxSelected` | `Dictionary<long, Mon>` | Selección múltiple en el Box, por id. |
| `_targets` | `List<Mon>` | Sobre qué actúa el menú del Box: un Pokémon o la selección. |
| `_held` | `List<Mon>` | Pokémon «en la mano» tras **Mover**, esperando ranura de destino. |
| `_busy` | `bool` | Hay trabajo en segundo plano; la interfaz está bloqueada. |
| `_refreshQueued` | `bool` | Un filtro cambió mientras se trabajaba; refrescar al terminar. |
| `_realBoxes` | `bool` | `true` si el Box muestra cajas reales; `false` si muestra resultados filtrados. |
| `_boxTitle` | `string` | Nombre de la caja visible (para el diálogo de renombrar). |
| `_saves` | `List<(long Id, string Label)>` | Partidas del filtro, para detectar cuándo reconstruirlo. |
| `_markWrites` | `Task` | Cadena de escrituras de marcas, para que lleguen a SQLite en orden. |
| `_onConfirm` | `Action` | Acción pendiente del diálogo de confirmación. |
| `_sprites` | `Dictionary<string, Texture2D>` | Caché de sprites por nombre. |

**Nodos de la interfaz**

| Campos | Tipo | Uso |
| --- | --- | --- |
| `_saveSlots`, `_boxSlots` | `Button[]` | Ranuras de las dos rejillas. |
| `_saveGrid` | `GridContainer` | Rejilla de la partida (cambia de columnas en Gen 1 y 2). |
| `_saveTitle`, `_saveBoxName`, `_boxName`, `_boxTotal`, `_status` | `Label` | Títulos, nombre de caja, total y barra de estado. |
| `_infoSprite`, `_infoName`, `_infoText` | `TextureRect`, `Label`, `Label` | Ficha rápida del centro. |
| `_depositSelected`, `_depositBox`, `_depositAll` | `Button` | Botones de depósito. |
| `_search`, `_sort`, `_gameFilter`, `_legality`, `_shinyOnly`, `_markedOnly` | `LineEdit`, `OptionButton`, `Button` | Filtros del Box. |
| `_selectToggle`, `_selectActions` | `Button` | Modo selección y botón «Acciones (n)». |
| `_menu`, `_marksMenu` | `PopupMenu` | Menú del Box y submenú de marcas. |
| `_fileDialog`, `_confirm`, `_rename`, `_renameEdit` | diálogos | Abrir partida, confirmar, renombrar caja. |
| `_details`, `_detailsText`, `_detailsSprite` | `AcceptDialog`… | Ficha completa. |
| `_stats`, `_statsText` | `AcceptDialog`, `RichTextLabel` | Estadísticas. |
| `_order`, `_orderBy` | `ConfirmationDialog`, `OptionButton` | Ordenar cajas. |
| `_language`, `_sound` | `OptionButton`, `Button` | Idioma y sonido. |
| `_overlay` | `Control` | Capa donde vuelan los sprites animados. |
| `_fx` | `Effects` | Sonido. |

**Arranque e infraestructura**

| Método | Qué hace |
| --- | --- |
| `_Ready()` | Construye la interfaz, prepara la carpeta y la base de datos en segundo plano, carga idioma y sonido, y abre la partida pasada por línea de comandos. |
| `Run(Action work, string error)` | Ejecuta trabajo bloqueante en `Task.Run` con la interfaz bloqueada. Devuelve `false` y muestra el error en la barra de estado si falla. **Todo acceso a disco pasa por aquí.** |
| `SetBusy(bool)` | Activa o libera el bloqueo y lanza el refresco pendiente. |
| `_UnhandledInput(InputEvent)` | Esc cancela un movimiento en curso. |

**Acciones**

| Método | Qué hace |
| --- | --- |
| `OpenSave(string path)` | Carga una partida y muestra su primera caja. |
| `MoveSaveBox(int delta)` | Cambia de caja en la partida (el equipo es la página anterior a la caja 1). |
| `MoveBoxPage(int delta)` | Cambia de caja o página en el Box. |
| `Turn(Control grid)` | Animación y sonido de pasar página. |
| `FilterChanged()` | Vuelve a la primera página y refresca el Box. |
| `RefreshBox(int? goToPos = null)` | Lee el Box: cajas reales sin filtro, lista paginada con filtro. Puede saltar a la caja de una posición. |
| `AskDeposit(int scope)` | Reúne lo que se va a depositar (0 selección, 1 caja, 2 todo) y pide confirmación. |
| `Confirm(title, ok, action, text)` | Muestra el diálogo de confirmación genérico. |
| `IsStillOpen(SaveService)` | Impide que una confirmación antigua actúe sobre otra partida abierta después. |
| `Reload(SaveService, int box)` | Relee la partida tras una operación. |
| `Deposit(SaveService, List<Mon>)` | Deposita, recarga la partida desde el archivo y anima los sprites. |
| `Withdraw(SaveService, List<Mon>)` | Retira del Box a la partida de Gen 7 abierta. |
| `FlyBetween(mons, from, fromBox, to)` | Anima hasta 30 sprites volando de una rejilla a la otra. |
| `OpenMenu(List<Mon> targets)` | Abre el menú del Box para un Pokémon o para la selección. |
| `BoxSlotClicked(int index)` | Clic en una ranura del Box: soltar, seleccionar o abrir el menú. |
| `SelectVisible(bool on)` | Selecciona todo lo visible o vacía la selección. |
| `Select(int index, bool on)` | Selecciona o deselecciona una ranura de la partida. |
| `ToggleMark(int bit)` | Pone o quita una marca en los objetivos y la escribe en segundo plano. |
| `PickUp(List<Mon>)`, `CancelHold()`, `DropHeld(int slot)` | Coger, cancelar y soltar en el flujo de **Mover**. |
| `MoveTo(List<long> ids, int slot)` | Mueve uno (con intercambio) o varios (a huecos libres) a la caja visible. |
| `GoToBox(Mon m)` | Limpia los filtros y muestra la caja real del Pokémon. |
| `Release(List<Mon>)` | Libera Pokémon del Box. |
| `ChangeLanguage(string code)` | Cambia el idioma de los nombres y relocaliza la base de datos. |
| `ShowStats()` | Calcula y muestra las estadísticas. |
| `Reorder(int order)` | Ordena las cajas del Box. |

**Vista**

| Método | Qué hace |
| --- | --- |
| `ShowSave()` | Actualiza títulos y rejilla de la partida. |
| `FillSlots(Button[] slots, Mon?[] mons, bool isSave)` | Pinta una rejilla: sprite, marcas, selección y estado activo. |
| `UpdateButtons()` | Actualiza textos y estado de los botones. |
| `ShowInfo(Mon?)` | Ficha rápida al pasar el cursor. |
| `ShowDetails(Mon)` | Ficha completa en BBCode. |
| `Sprite(string name)` | Textura del sprite con caché; si no hay variocolor usa el normal y, si no, `b_unknown`. |
| `MarkText(int marks)`, `Title(Mon)` | Marcas como símbolos y título del Pokémon (mote o especie, sexo, ★). |

**Construcción de la interfaz**

| Método | Qué hace |
| --- | --- |
| `BuildUi()` | Crea todos los nodos y conecta sus señales. |
| `BoxView(parent, slots, isSave, move)` | Navegación ◀ ▶ y rejilla de ranuras; conecta clic, clic derecho, cursor y arrastre. |
| `BuildTheme()` | Tema único de la aplicación, diálogos y menús incluidos. |
| `Flat(...)`, `Shadowed(StyleBoxFlat)` | Fábricas de `StyleBoxFlat`. |
| `Add<T>(Node parent, T child)` | Añade un hijo y lo devuelve, para encadenar. |
| `Text(text, size, color)` | Etiqueta con tamaño y color. |
| `Pill(text, onPressed)`, `Quiet<T>(T)`, `Primary(Button)` | Botón con acción, sin foco de teclado y con color de acento. |
| `Panel(Container parent)` | Tarjeta con borde; devuelve el `VBoxContainer` interior. |

**Ids del menú del Box (`_menu`)**: 0 Datos, 1 Marcar, 3 Mover, 4 Ir a su caja, 5 Retirar a la partida, 2 Liberar.

---

## Effects.cs

### `class Effects : Node`

Capa de «sensación»: sonidos generados por código (no hay archivos de audio) y animaciones con tweens.

| Miembro | Tipo | Significado |
| --- | --- | --- |
| `Sfx` | `enum` | `Select`, `Page`, `Deposit`, `Withdraw`, `Move`, `Release`, `Error`. |
| `Rate` | `const int = 22050` | Frecuencia de muestreo. |
| `_streams` | `Dictionary<Sfx, AudioStreamWav>` | Un clip sintetizado por efecto. |
| `_players`, `_next` | `AudioStreamPlayer[4]`, `int` | Cuatro reproductores en rotación, para solapar sonidos. |
| `Muted` | `bool` | Silencia todo. |

| Método | Qué hace |
| --- | --- |
| `_Ready()` | Crea los reproductores. |
| `Play(Sfx)` | Reproduce un efecto si no está silenciado. |
| `Tone(params (float Hz, float Seconds)[] notes)` *(privado, estático)* | Genera un clip mono de 16 bits: cada nota es un tono con ataque rápido y caída exponencial. |
| `Pop(Control)` *(estático)* | Animación de rebote al aparecer. |
| `FadeIn(CanvasItem)` *(estático)* | Fundido de entrada. |
| `Fly(Control layer, Texture2D sprite, Vector2 from, Vector2 to, double delay)` *(estático)* | Hace volar un sprite por la capa superior y lo libera al llegar. |

---

## PackageUpdater.cs

### `static class PackageUpdater`

Opción «Actualizar paquetes». Solo toca los números de versión de los `PackageReference` del `.csproj`; los paquetes
nuevos se usan tras la siguiente compilación en Godot.

| Miembro | Tipo | Significado |
| --- | --- | --- |
| `Update` | `record struct (Id, Current, Latest)` | Un paquete con versión estable más nueva. |
| `ProjectFile`, `BackupFile` | `static string` | Ruta de `PokemonBox.csproj` y de su copia `.bak`. |
| `Available` | `static bool` | `true` si existe el `.csproj` (no en una exportación). |
| `CheckAsync()` | `Task<List<Update>>` | Compara cada `PackageReference` con la última versión estable y no retirada de nuget.org. |
| `Apply(updates)` | `string?` | Escribe las versiones, compila a una carpeta temporal privada y, si algo falla, restaura el `.csproj` y `packages.lock.json`. Devuelve `null` o el motivo del fallo. |
