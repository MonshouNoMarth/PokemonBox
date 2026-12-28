# Roadmap

Estado del proyecto, de dónde viene y hacia dónde puede ir.
El mapa detallado del código (scripts, campos y métodos) está en la [referencia de scripts](REFERENCIA-SCRIPTS.md).

## Objetivo

Unificar en un solo archivo SQLite los Pokémon de todas las partidas de los juegos principales anteriores a Nintendo Switch
(Gen 1 a Gen 7), con una interfaz inspirada en Pokémon Box de GameCube, para poder reutilizar esos datos en otros proyectos.

## Estado actual: v0.10

| Área | Estado |
| --- | --- |
| Abrir partidas de Gen 1 a Gen 7 | ✅ |
| Ver equipo y cajas con sprites | ✅ |
| Ficha rápida y ficha completa | ✅ |
| Depósito en una transacción, con copia `.bak` | ✅ |
| Detección de clones exactos por hash | ✅ |
| Conversión a Gen 7 conservando el original | ✅ |
| Cajas reales de 60 ranuras con nombre | ✅ |
| Mover, intercambiar y arrastrar | ✅ |
| Marcas, liberar y selección múltiple | ✅ |
| Búsqueda, filtros y orden | ✅ |
| Filtro y análisis de legalidad (PKHeX) | ✅ |
| Ordenar cajas | ✅ |
| Retirada a partidas de Gen 7 | ✅ |
| Estadísticas | ✅ |
| Nombres en ocho idiomas | ✅ |
| Sonidos sintetizados y animaciones | ✅ |
| Tema oscuro único | ✅ |
| Documentación | ✅ |
| Actualizar paquetes NuGet desde la aplicación | ✅ |
| Pruebas automáticas | ❌ |
| Ejecutable sin editor de Godot | ❌ |
| Interfaz traducida | ❌ (solo español) |

### Mapa del código

| Script | Responsabilidad | Tipos | Métodos públicos principales |
| --- | --- | --- | --- |
| `SaveService.cs` | PKHeX.Core y archivos de partida | `Mon`, `SaveService` | `Load`, `ReadBox`, `ReadAll`, `Depositable`, `PrepareRemoval`, `PrepareWithdraw`, `FromBlob`, `ToLatest`, `Describe` |
| `BoxDatabase.cs` | SQLite | `BoxFilter`, `BoxDatabase` | `Init`, `Deposit`, `Withdraw`, `Box`, `Page`, `Count`, `BoxCount`, `Move`, `MoveMany`, `Reorder`, `Release`, `SetMarks`, `RenameBox`, `Relocalize`, `Stats`, `Saves`, `Setting`, `SetSetting` |
| `Main.cs` | Interfaz y estado de la vista | `Main` | `_Ready`, `Run`, `OpenSave`, `RefreshBox`, `Deposit`, `Withdraw`, `MoveTo`, `Release`, `ShowDetails`, `ShowStats`, `BuildUi`, `BuildTheme` |
| `Effects.cs` | Sonido y animaciones | `Effects` | `Play`, `Pop`, `FadeIn`, `Fly` |
| `PackageUpdater.cs` | Actualización de paquetes NuGet | `PackageUpdater` | `CheckAsync`, `Apply` |

## Historial de versiones

Reconstruido a partir del código, de las capturas de cada entrega y de las notas del proyecto.
Las versiones v0.1 a v0.10 se entregaron como archivos comprimidos; desde la v0.10 el código vive en este repositorio.

| Versión | Novedades |
| --- | --- |
| **v0.1** | Primera versión: abrir partidas de Gen 1 a 7, ver cajas, depósito de un solo sentido a `pokemonbox.sqlite` con copia `.bak` y detección de clones. |
| **v0.2 – v0.4** | El Box se traslada a la carpeta `PokemonBox` del usuario. Búsqueda, filtros por partida y variocolor, y orden. |
| **v0.5** | Menú del Box (Datos, Marcar, Liberar) y ficha completa. Columnas nuevas: estadísticas, Ball, fechas, huevo, Poder Oculto, Pokérus, PP, cintas, marcas y legalidad. Migración automática de bases anteriores. |
| **v0.6** | Cajas reales con posición fija (`box_pos`), mover y renombrar. Todo el Box se convierte a Gen 7 conservando el original (`original_*`). |
| **v0.7** | Tipos, estadísticas, selección múltiple, ordenar cajas, depósito del equipo, retirada a Gen 7, idiomas, sonido y animaciones. Los huevos dejan de convertirse. |
| **v0.8** | Rediseño de la interfaz: tema oscuro único con un solo color de acento. |
| **v0.9** | Filtro de legalidad (todos, solo legales, solo ilegales). |
| **v0.10** | Cajas del Box de 60 ranuras (10 × 6). Publicación en GitHub. |

El reparto exacto entre v0.2, v0.3 y v0.4, y parte del de v0.7, es aproximado.

## Decisiones de diseño

| Decisión | Motivo |
| --- | --- |
| Cuatro scripts, uno por módulo | Código compacto y fácil de recorrer; sin microarchivos. |
| PKHeX.Core por NuGet | Evita compilar el repositorio de PKHeX y simplifica actualizar. |
| `Microsoft.Data.Sqlite` sin ORM | Ligero y rápido; el esquema se genera de una sola lista (`Cols`). |
| Guardar el binario además de las columnas | El binario es la verdad; las columnas son para consultar. Permite migrar y relocalizar sin pérdida. |
| Formato común Gen 7 | Es el último formato previo a Switch y el destino natural de la cadena de transferencia de Gen 1 a 6. |
| Conservar `original_data` | La conversión no es reversible; el original nunca se pierde. |
| Identidad por SHA-256 del original | Detecta clones exactos sin depender de PID o EO. |
| Commit de SQLite antes de tocar la partida | Un fallo no puede perder un Pokémon. |
| Interfaz por código | Un solo archivo, sin escenas ni recursos de tema que sincronizar. |

### Criterio de conversión de Gen 1 y 2

Es el del Poké Transporter oficial, tal como lo implementa PKHeX:

- **Naturaleza:** experiencia total módulo 25.
- **IVs:** nuevos y aleatorios, con al menos tres a 31 (cinco en Mew y Celebi). Los DVs originales siguen en `original_data`.
- **EVs:** a cero.
- **Habilidad:** la oculta, si la especie la tiene.
- **Variocolor:** se mantiene.

Única diferencia deliberada con la transferencia oficial: se conserva el objeto equipado cuando existe en Gen 7.

## Limitaciones conocidas

- El depósito es de un solo sentido salvo para partidas de Gen 7.
- La retirada entrega el `pk7` convertido, no el original.
- No se admiten Let's Go, Gen 8 en adelante ni juegos secundarios (Colosseum, XD, Stadium, Ranch…).
- No se pueden editar los Pokémon: el proyecto es un visor y un almacén, no un editor.
- Los textos de la interfaz están solo en español.
- Liberar no se puede deshacer desde la aplicación.
- La vista filtrada no permite mover ni arrastrar.
- El arrastre solo funciona dentro de la caja visible; entre cajas se usa **Mover**.
- Los `.bak` de las partidas se acumulan sin límite.

### Pendiente de validar

Según las notas del proyecto, estos puntos no se habían podido comprobar con casos reales:

- Windows y el diálogo nativo de abrir archivo (las pruebas se hicieron en Linux).
- El sonido.
- Gen 5 con una partida real.

## Ideas futuras

Propuestas sin compromiso ni orden definitivo. Nada de esto está en marcha.

### Corto plazo

- **Ejecutable** para Windows, Linux y macOS, para no depender del editor de Godot.
- **Copias de seguridad del Box** desde la aplicación, y restaurar desde un `.bak`.
- **Limpieza de `.bak` antiguos** de las partidas.
- **Deshacer** la última liberación o el último movimiento.

### Medio plazo

- **Pokédex viviente:** qué especies y formas faltan en el Box.
- **Exportar:** `.pk7` sueltos, texto de Showdown, CSV y JSON.
- **Búsqueda avanzada:** por movimiento, habilidad, naturaleza, IVs, Ball, tipo y cinta.
- **Ver datos de la partida:** tiempo de juego, medallas, Pokédex.
- **Fondos y etiquetas de caja.**
- **Detección automática de partidas** en las carpetas habituales de emuladores.
- **Arrastrar entre la partida y el Box** para depositar y retirar.
- **Interfaz traducida** a los mismos idiomas que los nombres.
- **Tema claro** al estilo de Pokémon Box de GameCube, alternable con el oscuro.

### Largo plazo

- **Retirar el original** a una partida de su misma generación, cuando no se haya convertido con pérdida.
- **Juegos secundarios** con almacenamiento compatible (Colosseum, XD).
- **Gen 8 en adelante**, que exige decidir un nuevo formato común para el Box.
- **Pruebas automáticas** de `SaveService` y `BoxDatabase` con partidas de ejemplo.
- **API de solo lectura** o biblioteca para consumir el Box desde otros proyectos.

## Cómo proponer cambios

Abre una incidencia o un pull request en el repositorio. Si el cambio afecta al esquema o a un flujo, actualiza el documento de `docs/` correspondiente en el mismo cambio.
