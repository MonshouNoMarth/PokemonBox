# Pruebas: qué se ha demostrado ejecutándolo

Este documento recoge solo lo observado al ejecutar Pokémon Box v0.10 el 28 de diciembre de 2026, en Linux x64 con .NET SDK 10.0.116,
Godot 4.8.0, PKHeX.Core 26.12.2 y Microsoft.Data.Sqlite 10.0.16 (SQLite 3.54.0). Lo que no se ha ejecutado está en [Sin demostrar](#sin-demostrar).
Para repetirlo, consulta el [manual de desarrollo](MANUAL-DESARROLLO.md#8-probar-cambios).

## Resumen

| Prueba | Resultado |
| --- | --- |
| Batería completa | 188 de 188 pasan. Con el código anterior a estas correcciones fallan 25. |
| Fuzzing guiado por cobertura (AFL++) | 3.021.932 ejecuciones en 15 minutos por objetivo, sin caídas, bloqueos ni invariantes rotos en el código final. |
| ASan y UBSan sobre SQLite | Activos en toda esa ronda, sin avisos. |
| Mutación | 92,54 % de los cambios detectados (769 de 831). |
| Aplicación real en Godot | Depositar, retirar y rechazar un depósito, comprobado en pantalla, en el archivo y en SQLite. |

## Lo que hace la aplicación en ejecución real

Se abrió la aplicación en Godot (pantalla virtual) y se manejó con el ratón, siempre sobre copias de las partidas.

| Acción | Observado |
| --- | --- |
| **Depositar todo** en una partida real de Diamante/Perla | 477 Pokémon pasan al Box y las cajas quedan vacías. El `.bak` es idéntico, byte a byte, al archivo original. |
| Contenido de la base de datos | `integrity_check` correcto, 477 filas con 477 hashes distintos. En todas, el hash es el SHA-256 del binario original. |
| **Depositar todo** en una partida real de X | De 914 Pokémon se guardan 744 y se avisa de 170 clones exactos. El `.bak` es idéntico al original. |
| **Retirar** un Pokémon de Diamante a una partida de Sol | Aparece en el primer hueco libre de la caja y el Box pasa de 477 a 476. |
| **Depositar** después de que otro programa cambie la partida | «Otro programa ha modificado la partida desde que se abrió». Ni la partida ni el Box cambian. |

## Pruebas diferenciales

Cada resultado se compara con una segunda fuente:

| Se compara | Con | Alcance |
| --- | --- | --- |
| Cada Pokémon leído | PKHeX.Core usado directamente | 16 juegos de Gen 1 a 7, más las dos partidas reales (483 y 915 Pokémon con el equipo). |
| El binario guardado | El formato documentado, leído byte a byte sin PKHeX | Gen 1 a 7. |
| Un Pokémon releído del Box | El mismo antes de guardarlo | Todos los campos, Gen 1 a 7. |
| La conversión a Gen 7 | La transferencia de PKHeX | Especie, entrenador, nivel, movimientos, IVs (desde Gen 3) y objeto. |
| Las columnas de la base de datos | El Pokémon del que salen | 5 juegos, leídas con SQL directo. |
| Mover, ordenar, marcar, renombrar, liberar, filtrar | Un modelo en memoria con las mismas reglas | 4 series de 150 operaciones al azar, comprobadas tras cada una. |

En todos los depósitos y retiradas se comprueba además que no se pierde ni se duplica ningún Pokémon y que los no elegidos no se mueven
(en Gen 1 y 2 las cajas son listas sin huecos, así que suben de posición sin cambiar de orden).

## Fuzzing

AFL++ cambia la entrada guiándose por las ramas que alcanza en `PokemonBox.dll` y `PKHeX.Core.dll`.

| Objetivo | Qué se altera | Ejecuciones | Entradas que abrieron camino nuevo | Fallos en el código final |
| --- | --- | --- | --- | --- |
| `blob` | El binario de un Pokémon | 2.886.036 | 7.366 | 0 |
| `database` | Los bytes y los valores de `pokemonbox.sqlite` | 93.771 | 1.644 | 0 |
| `save` | La partida, con y sin checksums corregidos, seguida de depósito y retirada | 42.125 | 1.734 | 0 |

**Se comprobó que el fuzzer encuentra fallos.** Sobre el código anterior, `blob` los encuentra en menos de 40 segundos.

### ASan y UBSan

Los sanitizadores solo vigilan código nativo. El código C# lo comprueba .NET, y el único código nativo de la aplicación que lee archivos ajenos es SQLite.
Por eso `run.sh` con `SANITIZE=1` compila SQLite 3.54.0, la misma versión del paquete NuGet, con AddressSanitizer y UndefinedBehaviorSanitizer.

Para comprobar que funcionan se provocaron dos fallos en una copia de SQLite:

| Fallo provocado | Sin sanitizador | Con sanitizador |
| --- | --- | --- |
| Leer un byte fuera de un bloque de memoria | Pasa inadvertido | `heap-buffer-overflow`, y AFL++ lo guarda como caída |
| Desbordar un entero con signo | Pasa inadvertido | `signed integer overflow` |

## Fallos encontrados y corregidos

| Fallo | Encontrado por | Efecto | Ahora |
| --- | --- | --- | --- |
| PKHeX adivinaba el formato de un binario guardado | Fuzzing | Un Pokémon anómalo de Gen 6 se leía como Gen 7, con los datos mezclados. | Se lee siempre como la generación con la que se guardó. |
| PKHeX descifraba datos que ya estaban descifrados | Fuzzing | Un Pokémon con restos en el mote y el entrenador volvía del Box convertido en otro. | Los bytes se copian sin interpretarlos. |
| La conversión a Gen 7 podía fallar o devolver otra especie | Fuzzing | Un solo Pokémon anómalo bloqueaba el depósito entero o quedaba alterado. | Se guarda en su formato original. |
| Un índice de SQLite dañado pasaba la comprobación de arranque | AFL++ | Había Pokémon en la base de datos que no salían en ninguna caja, o la caja daba error. | Se detecta y se reconstruye a partir de las filas. |
| Un número enorme en una columna de sí o no | Fuzzing | La ventana de estadísticas daba error. | Se cuentan solo los valores 1. |
| Especies que no existen en su generación | AFL++ | En Gen 2, la especie 253 volvía convertida en huevo. | Se muestran bloqueadas y no se depositan. |
| Los tipos de Gen 1 y 2 usan otra numeración | Diferencial | Los huevos de Gen 2 guardaban un tipo equivocado, que afecta a las estadísticas y a ordenar por tipo. | Se traduce la numeración. |
| Los huevos malos de Gen 3 parecían ranuras vacías | Pruebas de reglas | No se veían. | Aparecen como «Datos dañados». |
| El proyecto no compilaba desde un clon | Al preparar las pruebas | .NET SDK 10.0.116 no admite el formato SHA-256 de este repositorio Git. | El `.csproj` no consulta Git. |

Los cuatro primeros y el de las especies inexistentes necesitan datos anómalos: ningún Pokémon de las dos partidas reales los provoca.
Los huevos de Gen 2 guardados antes de esta corrección conservan en la base de datos el número de tipo antiguo.

## Mutación

Stryker.NET cambia `SaveService.cs` y `BoxDatabase.cs` de cientos de formas y ejecuta las pruebas con cada cambio.

| Pasada | Cambios válidos | Detectados | Puntuación |
| --- | --- | --- | --- |
| Primera versión de las pruebas | 824 | 629 | 76,33 % |
| Pruebas reforzadas | 831 | 769 | 92,54 % |

De los 62 no detectados, 51 sobreviven y 11 están en líneas que ninguna prueba ejecuta. Son sobre todo textos de menús y mensajes, cambios que no alteran el resultado
(por ejemplo, `ins.Prepare()` solo acelera) y ramas de error difíciles de provocar: que PKHeX escriba una partida inválida, que falle la escritura del temporal
o que SQLite rechace el modo protegido. También sobrevive quitar `file.Flush(true)`, porque solo se nota en un corte de luz.

Stryker no puede cambiar `BoxDatabase.Upgrade` ni `Relocalize`, así que ahí se hicieron 16 cambios a mano: 13 detectados y 3 que no alteran el resultado.

## Sin demostrar

- **Windows y macOS.** Todo se ha ejecutado en Linux.
- **Partidas reales de otros juegos.** Solo se han usado de Diamante/Perla y X. Las demás son generadas.
- **Abrir en el juego la partida modificada.** Se comprueba que PKHeX la acepta y que sus checksums son correctos.
- **La interfaz** más allá de las acciones de la tabla: no tiene pruebas automáticas.
- **El actualizador de paquetes** no se ha ejecutado en esta ronda.
- **Cortes de luz** a mitad de una escritura.
- El fuzzing no demuestra que no queden fallos, solo que no aparecieron en esas ejecuciones.
