# Manual de desarrollo

Cómo está construido Pokémon Box y cómo ampliarlo. Para el detalle de cada método, consulta la
[referencia de scripts](REFERENCIA-SCRIPTS.md); para el esquema, [la base de datos](BASE-DE-DATOS.md).

## 1. Entorno

| Componente | Versión | Dónde se fija |
| --- | --- | --- |
| Godot Engine (.NET) | 4.8.0 | `PokemonBox.csproj` (`Godot.NET.Sdk/4.8.0`) |
| .NET / C# | `net10.0` / C# 14 | `PokemonBox.csproj` |
| PKHeX.Core | 26.12.2 (NuGet) | `PokemonBox.csproj` |
| Microsoft.Data.Sqlite | 10.0.16 (NuGet) | `PokemonBox.csproj` |
| Renderizador | GL Compatibility | `project.godot` |

PKHeX.Core se consume como **paquete NuGet**: no hace falta clonar ni compilar el repositorio de PKHeX.
Para actualizarlo se puede usar el botón **Actualizar paquetes** de la aplicación (`PackageUpdater.cs`) o cambiar a mano el número de versión en el `.csproj` y recompilar; revisa después `SaveService.cs`,
que es el único archivo que usa su API.

### Compilar y ejecutar

```bash
dotnet build                                  # compila el ensamblado
godot --path . --import                       # importa los sprites (solo la primera vez)
godot --path .                                # ejecuta
godot --path . -- /ruta/a/la/partida.sav      # ejecuta y abre una partida
```

Desde el editor: **Compilar** (martillo) y **Ejecutar** (F5).

### Qué no se versiona

`.gitignore` excluye `.godot/`, `.mono/`, `bin/`, `obj/`, `*.bak`, `*.tmp`, las partidas (`*.sav`, `*.dsv`) y las bases de datos (`*.sqlite`). Los archivos `.import` y `.uid` **sí** se versionan,
como recomienda Godot. La carpeta `docs/` tiene un `.gdignore` para que Godot no importe las capturas.

## 2. Arquitectura

Cuatro scripts cohesionados, uno por módulo. La regla es no fragmentar: una función nueva va al script del módulo al que pertenece.

```
┌───────────────────────── Main.cs (Control) ─────────────────────────┐
│  UI por código · estado de la vista · Run() = Task.Run + bloqueo    │
└──────┬─────────────────────────┬─────────────────────────┬──────────┘
       │                         │                         │
┌──────▼───────┐         ┌───────▼────────┐         ┌──────▼──────┐
│ SaveService  │◄────────┤  BoxDatabase   │         │   Effects   │
│ PKHeX.Core   │   Mon   │  SQLite        │         │ sonido/tween│
└──────┬───────┘         └───────┬────────┘         └─────────────┘
       │                         │
  archivo .sav            pokemonbox.sqlite
```

- **`SaveService`** es la única puerta a PKHeX.Core. Traduce cada `PKM` a un `Mon`.
- **`BoxDatabase`** es la única puerta a SQLite. Recibe y devuelve `Mon`.
- **`Main`** no toca disco directamente: todo pasa por `Run()`.
- **`Mon`** es un `record` inmutable. Se modifica con `with { … }`.

### El tipo `Mon`

`Mon` lleva a la vez los campos consultables (especie, nivel, IVs…) y el binario completo (`Data`).
La base de datos guarda ambos, pero **al leer solo se usa el binario**: `BoxDatabase.Read` llama a `SaveService.FromBlob`
y reconstruye el `Mon` entero con PKHeX. Las columnas existen para poder consultar con SQL, filtrar y ordenar.

Consecuencia práctica: los nombres siempre salen en el idioma activo, y una columna nueva se puede rellenar en bases antiguas sin perder nada.

## 3. Hilos

Godot solo permite tocar nodos desde el hilo principal, y PKHeX y SQLite bloquean. El patrón es siempre el mismo:

```csharp
Mon?[] mons = [];
if (!await Run(() => mons = _db.Page(0), "No se pudo leer el Box")) return;
_boxMons = mons;            // de vuelta en el hilo principal
FillSlots(_boxSlots, mons, false);
```

- `Run(work, error)` ejecuta `work` en `Task.Run`, pone `_busy = true` y desactiva los botones mientras dura.
- Si `work` lanza una excepción, `Run` la muestra en la barra de estado con el prefijo `error`, reproduce el sonido de error y devuelve `false`.
- Si ya hay trabajo en curso, `Run` devuelve `false` sin hacer nada. `RefreshBox` es la excepción: se apunta en `_refreshQueued` y se ejecuta al terminar.
- Dentro de `work` **no se toca ningún nodo**. Los resultados se dejan en variables locales y se aplican después del `await`.
- `BoxDatabase` abre una conexión por operación, así que no hay estado compartido entre hilos.
- Las marcas son la única escritura que no bloquea la interfaz: se encadenan en `_markWrites` para que lleguen en orden. Las operaciones que dependen de ellas (`Withdraw`, `Release`, `Reorder`) hacen `_markWrites.Wait()` primero.

## 4. Flujos de datos

### Depósito

```
Main.AskDeposit ─► SaveService.Depositable ─► confirmación ─► Main.Deposit
   └─► BoxDatabase.Deposit (una transacción)
         1. UPSERT en saves ................. RETURNING id
         2. por cada Mon: SaveService.ToLatest ─► INSERT, omite solo clones (comando preparado)
         3. SaveService.PrepareRemoval ...... comprueba y vacía ranuras, escribe y verifica .bak y .tmp
         4. COMMIT
         5. PendingSave.Commit .............. mueve .tmp sobre la partida
   └─► SaveService.Load de nuevo ............ la memoria refleja siempre el archivo
```

El orden de los pasos 4 y 5 es deliberado: si algo falla antes del `COMMIT`, la partida no se ha tocado;
si falla después, los Pokémon ya están en el Box. Nunca se pierde ninguno.

La inserción masiva usa `SqliteTransaction` más un `SqliteCommand` preparado una vez y reasignado por fila,
lo que convierte cientos de escrituras en una sola ráfaga de disco.

### Retirada (solo Gen 7)

```
BoxDatabase.Withdraw (una transacción)
   1. SaveService.PrepareWithdraw ... coloca pk7 en huecos libres, escribe .bak y .tmp
   2. DELETE de los colocados ....... si falta alguno, se cancela todo
   3. PendingSave.Commit
   4. COMMIT
```

Aquí la partida se sustituye antes del `COMMIT`: un fallo entre los pasos 3 y 4 puede duplicar un Pokémon, pero no perderlo.

### Conversión a Gen 7

`SaveService.ToLatest` usa `EntityConverter.ConvertToType(source, typeof(PK7), …)`, que recorre la cadena oficial de transferencia.
Reglas propias del proyecto:

- Los huevos y lo que ya es `pk7` no se convierten.
- Si la conversión deja al Pokémon sin objeto, se intenta recuperar el original (`ItemConverter` para Gen 2 y 3) siempre que Gen 7 lo permita.
- Si PKHeX falla al convertir o devuelve otra especie (binarios muy anómalos), el Pokémon se guarda en su formato original y no bloquea el depósito de los demás.
- `Hash`, `Legal`, `LegalityReport` y `Marks` se quedan con los valores del original.

### Seguridad

Las partidas y las bases de datos son **archivos no fiables**: pueden estar dañados o venir de otra persona. Reglas que hay que mantener:

- **Partidas.** `Load` limita el tamaño y convierte cualquier fallo de PKHeX en un mensaje. Al escribir se trabaja sobre una copia releída del disco, nunca sobre la partida en memoria, y se rechaza si el archivo ha cambiado desde que se abrió.
- **Ranuras.** Solo se vacía una ranura si su hash coincide con el del Pokémon depositado.
- **Resultado.** Antes de sustituir la partida se vuelve a leer lo generado y se comprueban los checksums y el número de Pokémon.
- **SQLite.** `Open` desactiva triggers y vistas. Si añades un trigger al esquema, la aplicación no lo ejecutará.
- **Índices.** `Verify` usa `integrity_check`, no `quick_check`: solo el primero detecta un índice que contradice a su tabla y esconde filas.
- **Binarios.** Lee los guardados con `SaveService.FromBytes`. `EntityFormat.GetFromBytes` y los constructores `PKn(byte[])` adivinan el formato y si hay cifrado, y con datos anómalos se equivocan.
- **Inserciones.** Solo se omite un clon (`ON CONFLICT(hash)`). No uses `INSERT OR IGNORE`: también oculta otros conflictos y el Pokémon se perdería.
- **Textos.** Los nombres que vienen de un archivo pasan por `SaveService.Clean`; en BBCode, además, por `Esc`.
- **Paquetes.** `nuget.config` solo permite nuget.org y `packages.lock.json` fija el SHA-512 de cada paquete. Versiona el lock cuando cambies una versión. Un aviso `NU1901` a `NU1904` al compilar indica una vulnerabilidad conocida.

## 5. Interfaz

- Toda la interfaz se crea en `Main.BuildUi()`. No hay escenas ni recursos de tema: `Main.tscn` solo aloja el script.
- El aspecto sale de `BuildTheme()` y de siete constantes de color (`Bg`, `Surface`, `Raised`, `Line`, `Ink`, `Muted`, `Accent`).
  Los diálogos y menús heredan el tema del nodo raíz.
- Variaciones de tema: `Primary` (acción principal) y `Slot` (ranura de Pokémon).
- Los ayudantes `Add`, `Text`, `Pill`, `Quiet`, `Primary` y `Panel` mantienen `BuildUi` compacto.
- Cada ranura es un `Button` con dos hijos: `TextureRect` (índice 0, el sprite) y `Label` (índice 1, las marcas).
  `FillSlots` depende de ese orden.
- Los sprites miden 68 × 56 y se muestran a tamaño nativo con filtro `Nearest`.

### Sprites

`SaveService.SpriteName` genera el nombre y `Main.Sprite` lo resuelve con caché:

```
b_<especie>[-<forma>][f][s].png      b_egg.png      b_unknown.png
```

`f` es la variante hembra y `s` la variocolor. Si no existe el sprite variocolor se usa el normal; si tampoco, `b_unknown`.

## 6. Convenciones

- **Código, identificadores y comentarios en inglés.** Los textos que ve el usuario, en español.
- C# moderno: constructores primarios, expresiones de colección `[..]`, `field`, tuplas, `is`/`switch` con patrones.
- `Nullable` activado. Los nodos se declaran con `= null!` y se asignan en `BuildUi`.
- Bytes con `Span<T>` / `stackalloc` cuando se manipulan (ver `Describe` y `Effects.Tone`).
- Errores: las capas inferiores lanzan excepciones con mensaje legible; `Main.Run` es el único `try/catch` de la interfaz.
- SQL siempre con parámetros (`$nombre`). La única interpolación permitida es la de listas de ids numéricos y nombres de columna de `Cols`.
- Comentarios: explican el porqué, no el qué.

## 7. Recetas

### Añadir un dato nuevo del Pokémon

1. Añade la propiedad a `Mon` (como propiedad `init` al final, para no romper el constructor posicional).
2. Rellénala en `SaveService.Describe`.
3. Añade la columna **al final** de `BoxDatabase.Cols`: `("nombre", "INTEGER", m => m.Propiedad)`.
4. Si quieres verla, añade una fila en `Main.ShowDetails`.

No hace falta escribir migración: al arrancar, `Upgrade` detecta la columna que falta, la crea con `ALTER TABLE`
y la rellena reconstruyendo cada Pokémon desde su binario.

Si el dato pertenece al **original** y no al `pk7` convertido, asígnalo también en `ToLatest` y léelo en `RowCols` y `Read`, como `OriginalMet`.

### Añadir un filtro al Box

1. Añade el campo a `BoxFilter` con valor por defecto neutro, para que `BoxFilter.None` siga significando «sin filtro».
2. Añade la condición a `Where` y su parámetro en `Bind`.
3. Crea el control en `BuildUi`, conéctalo a `FilterChanged` y pásalo al construir el `BoxFilter` en `RefreshBox`.
4. Restablécelo en `GoToBox`.

### Añadir un criterio de orden

- Para la lista filtrada: una entrada en `SortSql` y otra en el `OptionButton` `_sort`, en el mismo índice.
- Para «Ordenar cajas»: una entrada en `Orders` y un caso en el `switch` de `Reorder`.

### Añadir una opción al menú del Box

1. `_menu.AddItem("Texto", idNuevo)` en `BuildUi`.
2. Un caso en el manejador `_menu.IdPressed`. Usa `Confirm(…)` si la acción no se puede deshacer.
3. Si solo vale para un Pokémon, desactívala en `OpenMenu` cuando `targets.Count != 1`.

### Añadir un sonido

Añade el valor al `enum Sfx` y su entrada en `_streams` con `Tone((Hz, segundos), …)`.

### Admitir otro tipo de partida

1. Añade su clase al patrón de `SaveService.Load`.
2. Comprueba `GameName`, `SpriteName` y los nombres de lugar en `Describe` para esa generación.
3. Si su formato es posterior a `pk7`, hay que decidir antes el formato común del Box (ver el [roadmap](ROADMAP.md)).

## 8. Probar cambios

Las pruebas están en `Tests/`, un proyecto aparte que Godot no importa ni compila. Los resultados de la última ejecución están en [PRUEBAS.md](PRUEBAS.md).

```bash
dotnet test Tests                                            # todas (menos de un minuto)
POKEMONBOX_SAVES=/carpeta/con/partidas dotnet test Tests     # además, con partidas reales; trabaja sobre copias
POKEMONBOX_FUZZ=20 dotnet test Tests --filter FuzzTests      # veinte veces más entradas aleatorias
```

| Archivo | Qué comprueba |
| --- | --- |
| `DifferentialTests.cs` | La aplicación frente a PKHeX usado directamente, frente al formato binario documentado, frente a SQL y frente a un modelo en memoria. |
| `RulesTests.cs` | Las reglas de los apartados 4 y [Seguridad](#seguridad): rechazos, copias, enlaces, migraciones. |
| `FuzzTests.cs` | Entradas aleatorias repetibles y las que alguna vez fallaron. |
| `FuzzTargets.cs`, `Support.cs` | Puntos de entrada del fuzzing, generador de partidas e invariantes. |
| `Fuzz/` | Los mismos puntos de entrada bajo AFL++, guiados por cobertura. |

**Fuzzing guiado por cobertura** (Linux): `sudo apt install afl++`, `dotnet tool install -g SharpFuzz.CommandLine` y
`Tests/Fuzz/run.sh save 600` (`blob`, `save` o `database`, y los segundos). Al terminar repite cada fallo encontrado y lo muestra.
Copia su contenido en hexadecimal a `FuzzTests.Regressions`.

**Mutación**: `dotnet tool install -g dotnet-stryker` y, desde `Tests/`, `dotnet stryker`. Cambia el código de `SaveService` y `BoxDatabase`
de cientos de formas y comprueba que alguna prueba falla con cada una.

Las pruebas no cubren la interfaz. Lista mínima manual antes de subir un cambio:

- Compila sin avisos nuevos (`dotnet build`).
- Abre una partida de Gen 1 o 2, una de Gen 3 a 5 y una de Gen 7.
- Deposita una selección, una caja y un equipo. Comprueba el `.bak` y que la partida abre en el juego o en PKHeX.
- Deposita dos veces el mismo Pokémon desde una copia de la partida: debe contarse como clon.
- Mueve, intercambia, marca, renombra una caja, ordena y libera.
- Retira a una partida de Gen 7.
- Arranca con un `pokemonbox.sqlite` de una versión anterior para probar las migraciones.

Trabaja siempre con copias de partidas y de la base de datos.

## 9. Flujo de trabajo con Git

- `main` es la rama estable. Los cambios llegan como commits o pull requests, no como archivos comprimidos.
- Mensajes de commit en inglés y en imperativo.
- Si cambias una firma pública, el esquema o un flujo, actualiza en el mismo commit el documento de `docs/` que lo describe.

## 10. Licencia

PKHeX.Core y los sprites son GPLv3, así que el conjunto se distribuye bajo GPLv3 (`LICENSE-GPL3`).
