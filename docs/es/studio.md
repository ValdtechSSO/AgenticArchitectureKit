# AAK Studio

[English — canonical](../studio.md)

AAK Studio es la interfaz opcional del kit en el navegador. Abre informes de
validación, compara dos de ellos y, cuando se inicia con `aak studio`, valida un
repositorio y muestra su arquitectura. Se ejecuta en el navegador como C#
compilado a WebAssembly; el motor de Python instalado sigue siendo el dueño de
cada regla y de cada resultado.

## Instalar

```bash
pip install "agentic-architecture-kit[ui]==0.5.0"
```

El extra `ui` añade `agentic-architecture-kit-studio`, que solo contiene los
recursos publicados del navegador, exactamente en la versión del kit. Un
`pip install agentic-architecture-kit` normal sigue siendo solo CLI y nunca
necesita .NET.

## Iniciar

Desde el repositorio que quieres revisar:

```bash
aak studio
```

`aak studio` imprime una dirección como `http://127.0.0.1:8735/#session=…`.
Abre esa dirección completa: lo que va después de `#` es un secreto de esta
sesión que el navegador nunca envía a ningún servidor. Pulsa Ctrl+C para
detenerlo.

| Opción | Significado |
| --- | --- |
| `--root RUTA` | Repositorio que se valida en lugar del directorio actual. |
| `--port N` | Puerto local estable (8735 por defecto). El mismo puerto conserva el almacenamiento del navegador para ese repositorio. |
| `--temporary` | Deja que el sistema elija un puerto libre. Lo que la página guarde en el navegador no se conserva. |
| `--assets DIR` | Sirve recursos publicados desde un directorio en lugar del paquete instalado (también `AAK_STUDIO_ASSETS`). |
| `--timeout S` | Detiene una validación que dure más de S segundos (300 por defecto). |
| `--allow-edits` | Permite que esta sesión cambie las áreas de feature de un módulo en la política (ver **Política**) y cree los archivos de configuración (ver **Configuración**). Sin él, no se puede escribir nada. |

## Qué puedes hacer

- **Informe:** abre un informe JSON escrito por `aak validate --format json`, o
  pulsa **Validar** cuando estés conectado. El modo estricto
  (`--fail-on-review`) está activo por defecto; una base Git opcional activa
  los hallazgos comparativos. Los recuentos siempre coinciden con los del CLI;
  un error de configuración (salida 2) se muestra aparte.
- **Comparar:** elige un informe anterior y uno posterior para ver qué apareció,
  desapareció o cambió de estado. Los hallazgos solo se emparejan por una huella
  de revisión idéntica o por ser el único candidato; lo demás se marca como
  incierto.
- **Arquitectura** (solo conectado): propietarios declarados y dependencias
  observadas con su procedencia, dependencias sin propietario declarado,
  permisos declarados y los consumidores directos de una ruta. Un hallazgo se
  enlaza con una dependencia solo cuando el informe abierto procede exactamente
  de las mismas entradas; si el repositorio cambia, la vista queda
  desactualizada hasta que la actualices.
- **Tareas** (solo conectado): tareas largas registradas con `aak checkpoint`.
  Elige una tarea para ver su estado frente al plan original que registra su
  cadena, lo que requiere atención (un plan ausente o cambiado, cambios sin
  reanudación, pruebas que no pasaron, invariantes en riesgo, riesgos abiertos)
  y cada checkpoint en una línea temporal con sus pruebas y su siguiente
  objetivo. Leer una tarea nunca escribe un recibo de reanudación, y AAK Studio
  nunca afirma que un agente esté trabajando ahora.
- **Política** (solo conectado): las áreas de feature de un módulo. Con
  `--allow-edits` puedes añadir o quitar áreas y pulsar **Vista previa**: el
  cambio se valida en una copia temporal del repositorio y ves el diff, los
  hallazgos que cambian y las decisiones que requiere. Un cambio con una
  configuración no válida o con un fallo nuevo se rechaza. Tras tu confirmación,
  el archivo de política se escribe de forma atómica; si cambió mientras tanto,
  la escritura se rechaza, y si falla se restaura el original. No se prepara ni
  se hace commit de nada: revisa el cambio y registra sus decisiones en un PR.
- **Gobierno** (solo conectado): revisiones pendientes con su huella exacta,
  registros de revisión y de excepción con el estado que les da el motor (una
  revisión obsoleta deja su sujeto pendiente; un hallazgo eximido sigue
  `WAIVED`) y la autoridad declarada. Selecciona hallazgos pendientes para
  preparar una plantilla de revisión, o prepara un borrador de excepción para un
  hallazgo que falla, y cópialo. AAK Studio nunca escribe, aprueba ni fusiona una
  revisión o excepción: la autoridad completa el borrador y lo registra mediante
  un PR revisado.
- **Configuración** (solo conectado): un asistente para adoptar AAK en el
  repositorio en que se inició `aak studio`, o para inicializar un proyecto
  nuevo allí. Responde las preguntas de gobierno (CODEOWNER, autoridad, rama
  protegida, adaptador, CI de GitHub) y pulsa **Vista previa**: `aak adopt` o
  `aak init` se ejecuta en una copia aislada de preparación y ves cada archivo
  que crearía con su contenido, los archivos existentes que conserva, las
  acciones pendientes y una validación del resultado. Con `--allow-edits` puedes
  crear después los archivos: solo se crean los que no existen, nunca se
  sobrescribe trabajo existente, si falla una creación se elimina todo lo creado
  en esa operación y no se hace commit de nada.
- Las etiquetas están en español e inglés. Los identificadores de regla, los
  ámbitos, los mensajes y la evidencia nunca se traducen.

## Uso sin conexión

Una vez instalado, AAK Studio no necesita red: los recursos se sirven desde el
paquete instalado en una dirección local y los informes no salen del navegador.
Para instalarlo en una máquina sin conexión, descarga los dos wheels en una
máquina conectada e instálalos juntos:

```bash
pip download "agentic-architecture-kit[ui]==0.5.0" --no-deps -d wheels
pip download agentic-architecture-kit-studio==0.5.0 --no-deps -d wheels
pip install --no-index --find-links wheels "agentic-architecture-kit[ui]==0.5.0"
```

Abrir un informe guardado solo necesita el navegador; sin `aak studio`, la vista
Arquitectura explica que no está disponible.

## Solución de problemas

| Mensaje o síntoma | Qué hacer |
| --- | --- |
| `the AAK Studio assets are not installed` | Instala el extra `ui` en la versión del kit, o usa `--assets`. |
| `agentic-architecture-kit-studio X is installed, but this is AAK Y` | Instala versiones iguales: `pip install "agentic-architecture-kit[ui]==Y"`. |
| `port 8735 is not available` | Detén el otro programa, elige `--port` o inicia una sesión `--temporary`. |
| La página dice que el navegador no puede ejecutar AAK Studio | Usa Chromium 137, Firefox 131, Safari 18.4 o posterior (excepciones y SIMD de WebAssembly). |
| `Unauthorized` o no aparece el panel **Repositorio conectado** | Abre la dirección completa que imprimió `aak studio`, incluido `#session=…`. |
| **Desconectado: se muestra el último informe** | `aak studio` se detuvo o el equipo entró en reposo. Vuelve a iniciarlo y abre la nueva dirección. |
| La vista Arquitectura dice que está desactualizada | Cambió la revisión o la política. Pulsa **Actualizar** antes de relacionarla con un informe. |

## Seguridad

`aak studio` solo responde en `127.0.0.1`, comprueba el Host y el Origin de cada
petición, exige el secreto de sesión en su API, no permite acceso desde otros
orígenes y solo sirve los recursos instalados. No escribe nada salvo que se
inicie con `--allow-edits`, y aun así nunca prepara, hace commit ni push. Cada validación ejecuta el CLI
como subproceso con argumentos fijos; una base Git se resuelve a un commit antes
de usarse. Consulta ADR-004 a ADR-008 en `architecture/decisions/`.
