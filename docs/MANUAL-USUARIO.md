# Manual de usuario

Pokémon Box v0.10. Guarda en un solo lugar los Pokémon de tus partidas de Gen 1 a Gen 7.

- [1. Antes de empezar](#1-antes-de-empezar)
- [2. Instalación](#2-instalación)
- [3. La ventana](#3-la-ventana)
- [4. Abrir una partida](#4-abrir-una-partida)
- [5. Depositar en el Box](#5-depositar-en-el-box)
- [6. Trabajar con el Box](#6-trabajar-con-el-box)
- [7. Retirar a una partida](#7-retirar-a-una-partida)
- [8. Estadísticas, idioma y sonido](#8-estadísticas-idioma-y-sonido)
- [9. Copias de seguridad y recuperación](#9-copias-de-seguridad-y-recuperación)
- [10. Atajos](#10-atajos)
- [11. Problemas frecuentes](#11-problemas-frecuentes)

## 1. Antes de empezar

Tres cosas que conviene saber:

1. **Depositar modifica tu partida.** Los Pokémon depositados se quitan de la partida y el archivo se guarda. La aplicación crea antes una copia `.bak`, pero trabaja siempre sobre copias de tus partidas si son importantes para ti.
2. **Todo lo que entra en el Box se convierte a Gen 7.** Así todos los Pokémon comparten el mismo sistema. El original no se pierde: queda guardado junto al convertido.
3. **Solo las partidas de Gen 7 pueden recibir Pokémon del Box** (Sol, Luna, Ultrasol, Ultraluna). Para el resto de juegos, el depósito es de un solo sentido.

**Partidas admitidas:** juegos principales de Gen 1 a Gen 7 (Rojo/Azul/Amarillo, Oro/Plata/Cristal, Rubí/Zafiro/Esmeralda/RojoFuego/VerdeHoja, Diamante/Perla/Platino/HeartGold/SoulSilver, Negro/Blanco y sus secuelas, X/Y, Rubí Omega/Zafiro Alfa, Sol/Luna, Ultrasol/Ultraluna). No se admiten Let's Go, Gen 8 en adelante ni juegos secundarios.

## 2. Instalación

Necesitas:

- [Godot Engine 4.8.0](https://godotengine.org/download), edición **.NET** (no la estándar).
- [.NET SDK 10](https://dotnet.microsoft.com/download).
- Conexión a Internet la primera vez que compiles.

Pasos:

1. Descarga o clona el repositorio.
2. Abre Godot, pulsa **Importar** y elige el archivo `project.godot`.
3. Espera a que termine de importar los sprites (unos segundos la primera vez).
4. Pulsa **Compilar** (el icono del martillo, arriba a la derecha).
5. Pulsa **Ejecutar** (F5).

## 3. La ventana

![Ventana principal](img/principal.png)

| Zona | Contenido |
| --- | --- |
| **Cabecera** | Sonido, idioma, Estadísticas, Ordenar cajas, Carpeta del Box, Actualizar paquetes y Abrir partida. |
| **Izquierda: la partida** | Juego, entrenador e ID; la caja visible con ◀ ▶; los botones de depósito. |
| **Centro: la ficha** | Datos del Pokémon por el que pasas el cursor. |
| **Derecha: el Box** | Total, filtros, la caja visible con ◀ ▶ y los botones de selección. |
| **Barra inferior** | Mensajes de estado y errores. |

## 4. Abrir una partida

- Pulsa **Abrir partida…** y elige el archivo, o **arrástralo a la ventana**.
- Valen los formatos habituales: `.sav`, `.dsv`, el archivo `main` de 3DS…
- Con ◀ ▶ recorres las cajas. La página anterior a la caja 1 es el **Equipo**.
- **Pasa el cursor** por un Pokémon para ver su ficha rápida.
- **Clic derecho** abre la ficha completa.

![Ficha completa](img/datos.png)

La ficha completa muestra datos generales, origen, estadísticas con IVs y EVs, movimientos con PP, cintas, el análisis de legalidad de PKHeX y los datos técnicos (formato, PID, hash).

## 5. Depositar en el Box

| Botón | Qué deposita |
| --- | --- |
| **Depositar selección (n)** | Los Pokémon que hayas marcado con clic. La selección se conserva al cambiar de caja. |
| **Depositar caja** / **Depositar equipo** | Todo lo que hay en la página visible. |
| **Depositar todo** | Todas las cajas del PC. El equipo no se incluye. |

Siempre se pide confirmación. Al aceptar:

1. Los Pokémon se guardan en el Box, en los huecos libres **a partir de la caja del Box que estés viendo**.
2. Se crea una copia `archivo.AAAAMMDD-HHMMSS-mmm.bak` junto a la partida.
3. Los Pokémon se quitan de la partida y la partida se guarda.

Casos especiales:

- **Clones exactos.** El Box guarda un solo ejemplar de cada binario. Un clon exacto de algo que ya está en el Box no se guarda otra vez, pero **sí se quita de la partida** (sigue en el `.bak`).
- **Ranuras bloqueadas.** Los Pokémon con datos dañados o en ranuras protegidas (equipos de combate de Gen 7) se ven atenuados y no se depositan.
- **El equipo.** El primer miembro nunca sale, para que la partida no se quede sin equipo.
- **Huevos.** Se guardan en su formato original, sin convertir a Gen 7.
- **Gen 1 y 2.** Al convertirse reciben IVs, naturaleza y habilidad nuevos, igual que en el Poké Transporter.
- **Objetos.** A diferencia de la transferencia oficial, se conserva el objeto equipado cuando existe en Gen 7.

## 6. Trabajar con el Box

### Cajas reales

Sin filtros activos, el Box muestra sus **cajas de 60 ranuras** (10 × 6). Cada Pokémon tiene un sitio fijo.

- ◀ ▶ cambian de caja. Siempre hay una caja vacía al final.
- **Clic en el nombre de la caja** para cambiarlo. Si lo dejas vacío vuelve a `Caja N`.

### El menú de un Pokémon

**Clic en un Pokémon del Box** abre su menú:

| Opción | Qué hace |
| --- | --- |
| **Datos** | Ficha completa. |
| **Marcar** | Pone o quita las marcas ● ▲ ■ ♥ ★ ◆. Empiezan siendo las que tenía en el juego. |
| **Mover** | Lo coges; haz clic en la ranura de destino. Puedes cambiar de caja antes. Clic derecho o Esc cancela. |
| **Ir a su caja** | Limpia los filtros y muestra la caja donde está. |
| **Retirar a la partida (Gen 7)** | Lo devuelve a la partida abierta. Ver [sección 7](#7-retirar-a-una-partida). |
| **Liberar** | Lo borra del Box **para siempre**, previa confirmación. |

Dentro de una misma caja también puedes **arrastrar** un Pokémon a otra ranura. Si el destino está ocupado, se intercambian.

### Buscar y filtrar

| Control | Efecto |
| --- | --- |
| Cuadro de búsqueda | Especie, mote o entrenador original. |
| Orden | Depósito, nº de Pokédex, nivel o nombre. |
| Partida | Solo lo depositado desde una partida concreta. |
| Legalidad | Todos, solo legales o solo ilegales según PKHeX. |
| **★** | Solo variocolores. |
| **Marcados** | Solo Pokémon con alguna marca. |

Con cualquier filtro u orden activo, el Box deja de mostrar cajas reales y enseña una **lista de resultados** paginada. En esa vista no se puede mover ni arrastrar; usa **Ir a su caja** para volver al sitio real de un Pokémon.

### Selección múltiple

- Activa **Selección** y haz clic en varios Pokémon, o usa **Ctrl + clic** sin activarla.
- **Caja** selecciona todo lo visible. **Nada** vacía la selección.
- **Acciones (n)** abre el menú para toda la selección: Marcar, Mover, Retirar o Liberar.
- Al mover varios, ocupan los huecos libres a partir de la ranura elegida.

### Ordenar cajas

**Ordenar cajas** recoloca todo el Box sin huecos según un criterio: nº de Pokédex, tipo, juego de origen, nivel, nombre, orden de depósito, o solo compactar los huecos manteniendo el orden.
Antes de ordenar se guarda la disposición anterior en `pokemonbox.sqlite.antes-de-ordenar.bak`.

## 7. Retirar a una partida

Con una partida de **Gen 7** abierta, **Retirar a la partida** devuelve Pokémon del Box:

- Se colocan en los huecos libres de la partida, a partir de la caja de la partida que estés viendo.
- Se crea un `.bak` de la partida, la partida se guarda y los Pokémon se borran del Box.
- Se quedan en el Box los que no caben y los que no existen en ese juego (por ejemplo, una especie, forma, movimiento u objeto exclusivo de Ultrasol/Ultraluna en una partida de Sol/Luna). La barra de estado dice cuántos.

Con una partida de otra generación, la opción aparece desactivada.

## 8. Estadísticas, idioma y sonido

![Estadísticas](img/estadisticas.png)

- **Estadísticas**: totales (Pokémon, especies distintas, variocolores, huevos, legales, marcados, nivel 100) y desgloses por partida, generación de procedencia, juego de origen, tipo, Ball y especies más repetidas.
- **Idioma**: español, inglés, francés, italiano, alemán, japonés, coreano o chino. Cambia los nombres de Pokémon, movimientos, objetos y lugares, también dentro de la base de datos. Los textos de la interfaz siguen en español.
- **Sonido**: activa o silencia los efectos. La preferencia se recuerda.

### Actualizar paquetes (opcional)

![Actualizar paquetes](img/actualizar-paquetes.png)

**Actualizar paquetes** consulta en nuget.org si hay versiones **estables** y no retiradas más nuevas de los paquetes del proyecto
(`PKHeX.Core`, `Microsoft.Data.Sqlite`); las preliminares se ignoran. Al arrancar, la aplicación hace la misma consulta
y, si hay novedades, el botón muestra cuántas. Nada cambia hasta que pulsas **Actualizar** en el diálogo:

1. Se guarda el `.csproj` anterior como `PokemonBox.csproj.bak` y se escriben las versiones nuevas.
2. Se comprueba que el proyecto compila con ellas (necesita .NET SDK). Si no compila o no se puede comprobar, se deja todo como estaba y se avisa.
3. Cierra la aplicación, pulsa **Compilar** en Godot y vuelve a ejecutarla para usar los paquetes nuevos.

Para volver atrás, sustituye `PokemonBox.csproj` por `PokemonBox.csproj.bak` y compila. El botón solo aparece cuando
la aplicación se ejecuta desde el proyecto de Godot.

## 9. Copias de seguridad y recuperación

El Box está en la carpeta `PokemonBox` de tu carpeta de usuario; el botón **Carpeta del Box** la abre.

| Quiero… | Cómo |
| --- | --- |
| Hacer una copia del Box | Cierra la aplicación y copia `pokemonbox.sqlite`. |
| Llevar el Box a otro ordenador | Copia `pokemonbox.sqlite` a la carpeta `PokemonBox` del otro equipo. |
| Deshacer un depósito | Junto a la partida hay un `.bak` con fecha y hora de justo antes. Renómbralo con el nombre original. Los Pokémon seguirán además en el Box. |
| Deshacer «Ordenar cajas» | Cierra la aplicación y sustituye `pokemonbox.sqlite` por `pokemonbox.sqlite.antes-de-ordenar.bak`. |
| Recuperar un Pokémon liberado | No se puede desde el Box. Solo existe ya en un `.bak` de la partida, si lo conservas. |

Los `.bak` de las partidas se acumulan: borra los antiguos cuando ya no los necesites.

## 10. Atajos

| Acción | Atajo |
| --- | --- |
| Abrir una partida | Arrastrar el archivo a la ventana |
| Ficha completa (partida) | Clic derecho |
| Menú del Pokémon (Box) | Clic |
| Añadir a la selección (Box) | Ctrl + clic |
| Mover dentro de la caja | Arrastrar |
| Cancelar un movimiento | Esc o clic derecho |
| Renombrar caja | Clic en su nombre |

## 11. Problemas frecuentes

**«El archivo no es una partida de Pokémon reconocible.»**
El archivo no es una partida o está comprimido o cifrado por un emulador. Exporta la partida en formato crudo.

**«Partida no admitida».**
Es un juego fuera de Gen 1 a 7 o un juego secundario.

**Un Pokémon aparece atenuado y no se deja seleccionar.**
Su ranura está bloqueada: datos dañados, equipo de combate de Gen 7 o único miembro del equipo.

**He depositado y el contador del Box no sube lo esperado.**
Parte eran clones exactos de Pokémon que ya estaban en el Box. La barra de estado indica cuántos.

**No puedo mover ni arrastrar en el Box.**
Hay un filtro u orden activo. Usa **Ir a su caja** o limpia los filtros.

**«Retirar a la partida» está desactivado.**
No hay partida abierta o no es de Gen 7.

**Faltan sprites o salen como interrogante.**
Vuelve a importar el proyecto en Godot para que procese la carpeta `Sprites/pokemon`.

**No compila: no encuentra PKHeX.Core.**
Hace falta Internet la primera vez para que NuGet descargue los paquetes. Comprueba también que usas la edición .NET de Godot y .NET SDK 10.

**«Otro programa ha modificado la partida desde que se abrió».**
El emulador u otro programa la ha guardado mientras tanto. No se ha cambiado nada: vuelve a abrirla en Pokémon Box y repite la operación. Cierra el juego antes de depositar o retirar.

**Un Pokémon aparece como «Datos dañados».**
Sus datos no se pueden leer. Se muestra para que sepas que está ahí, pero no se puede depositar ni retirar.

**«pokemonbox.sqlite está dañado».**
La base de datos no supera la comprobación de integridad. No se ha modificado; restaura una copia de seguridad.

**«No se pudo abrir la base de datos».**
Otro programa tiene abierto `pokemonbox.sqlite` con un bloqueo de escritura, o la carpeta no tiene permisos. Cierra el otro programa y vuelve a intentarlo.
