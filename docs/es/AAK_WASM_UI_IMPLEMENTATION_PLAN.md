# Plan de implementación de AAK Studio

[English](../AAK_WASM_UI_IMPLEMENTATION_PLAN.md) · Propuesta · 16 de diciembre de 2026

## 1. Primera entrega

Desde un repositorio de confianza, ejecutar `aak studio`, abrir la URL local y pulsar **Validar**. Ver el mismo resultado que en la CLI, filtrar los hallazgos pendientes, abrir una regla y localizar la dependencia afectada en el mapa cuando haya evidencia que la identifique. Tras corregir el código fuera de la interfaz, volver a validar y ver qué ha cambiado. Esta entrega no edita la configuración del repositorio.

**Requisito confirmado.** AAK Studio se ejecuta en el navegador con C# compilado a WebAssembly y [DnetNetWasmUI](https://github.com/ValdtechSSO/DnetNetWasmUI). El puente local, la distribución y el orden de entrega son propuestas. Este plan no concede permisos de arquitectura.

| Modo | Acciones disponibles | Límites |
| --- | --- | --- |
| Solo navegador | Abrir un informe JSON local, filtrar resultados, consultar evidencias y comparar dos informes. | Mostrar una instantánea histórica. Sin subir datos, ejecutar la CLI ni editar archivos. Un informe por sí solo no permite reconstruir el grafo completo. |
| Conectado mediante `aak studio` | Servir el mismo paquete WASM y una API local desde el mismo origen. Ejecutar AAK sobre un repositorio seleccionado. Más adelante, previsualizar y aplicar cambios concretos. | Python y las herramientas fijadas por el proyecto se ejecutan localmente. Sin servicio remoto ni servidor de base de datos. |

## 2. Base técnica y responsabilidades

Se han revisado AAK `0.5.0` en `c81cf5c` y DnetNetWasmUI en `3c77831`. Usar como referencia [Minimal](https://github.com/ValdtechSSO/DnetNetWasmUI/tree/3c778315eec469b4c77f3cce6de68f5c38994464/samples/Dnet.NetWasm.Minimal) para consumir los paquetes y [TraceViewer](https://github.com/ValdtechSSO/DnetNetWasmUI/tree/3c778315eec469b4c77f3cce6de68f5c38994464/samples/Dnet.NetWasm.TraceViewer) para abrir archivos e integrar el navegador. Fijar y probar esta combinación antes de desarrollar las pantallas.

- SDK de .NET `11.0.100` según el `global.json` de la biblioteca, `NetWasm.Sdk 0.16.1`, destino `net10.0-netwasm`, `JsModule`, host `page`, `NwUi.Browser 0.21.0` y `Dnet.NetWasm 0.1.0-preview.1`. Limitar la configuración del SDK a la compilación de la interfaz. Consumir paquetes NuGet sin depender de un repositorio vecino.
- Usar el tema `modern` de la biblioteca: referenciar `Dnet.NetWasm.Themes 0.1.0-preview.1` y fijar `data-dnet-theme="modern"` en el elemento raíz de `index.html`. Igual que [TraceViewer](https://github.com/ValdtechSSO/DnetNetWasmUI/tree/3c778315eec469b4c77f3cce6de68f5c38994464/samples/Dnet.NetWasm.TraceViewer), poner `NetWasmUIInjectAssets` a `false` y enlazar `dnet-styles.css`, después solo `_content/Dnet.NetWasm.Themes/styles/theme/modern.css` y por último la hoja propia de la aplicación. El [Showcase](https://github.com/ValdtechSSO/DnetNetWasmUI/tree/3c778315eec469b4c77f3cce6de68f5c38994464/samples/Dnet.NetWasm.Showcase) lo muestra junto a los demás temas. El tema solo redefine los tokens `--dnet-sys-*` y no tiene variante oscura, así que se distribuye un único tema sin selector. Personalizar mediante tokens de diseño, nunca sobrescribiendo las clases de los componentes. Usar `DnetThemeScope` solo si una zona debe ser distinta, para que sus capas superpuestas conserven el tema.
- Arrancar con `BrowserApp.Start`, `AddDnet`, señales reactivas y un único `DnetOverlay` en la raíz. Cargar una sola vez los estilos de Dnet y `dnet.mjs`. Usar `DesktopLayout` para navegar, `BlgGrid` para los resultados, `DnetTree` para explorar responsables y diálogos para los cambios. Limitar JavaScript a la integración con el navegador. Probar la lectura de JSON en la compilación AOT publicada antes de elegir el serializador.
- Mantener filtros, selección, comparación y presentación en WASM. El motor Python instalado se encarga de validar, generar evidencias, acceder a Git e interpretar las políticas. Reutilizar sus resultados estructurados. La CLI y la integración continua deben seguir funcionando sin interfaz ni SDK de .NET. Los archivos del repositorio son la fuente de verdad.
- Organizar las interacciones por funcionalidad dentro de un único proyecto de navegador. Mantener el adaptador HTTP mínimo. Introducir un worker solo si las mediciones indican que el análisis de datos o el diseño del grafo bloquean la interacción. Mantener el grafo en AAK hasta que haya otro consumidor real.

### Persistencia opcional en el navegador

Si AAK Studio necesita conservar datos propios entre sesiones, usar [DnetSQLite.NetWasm](https://github.com/ValdtechSSO/DnetVisionLab/tree/082c9ce6a503981420c22d938a6969869191ba0e/src/DnetSQLite.NetWasm) del repositorio DnetVisionLab con SQLite WASM 3.55.0 (`@sqlite.org/sqlite-wasm@3.55.0-build1`). Seguir el [ejemplo AOT](https://github.com/ValdtechSSO/DnetVisionLab/tree/082c9ce6a503981420c22d938a6969869191ba0e/tools/e2e/sqlite) para ejecutar SQLite en un worker dedicado y guardar los datos en OPFS mediante `SqliteDatabase.OpenAsync`. Mantener en memoria los datos temporales de la sesión.

OPFS separa los datos por origen. Con la persistencia activa, conservar el mismo protocolo, host y puerto entre arranques y usar un nombre de base estable por repositorio. Si el puerto está ocupado o no hay acceso a OPFS, avisar al usuario antes de ofrecer una sesión temporal. Probar la recuperación tras reiniciar Studio y el aislamiento entre repositorios. Borrar la base local debe dejar intactos los archivos y las evidencias de AAK.

## 3. Secuencia de entregas

Los intervalos son estimaciones en jornadas de una persona e incluyen pruebas. Revisarlos tras P0. Presuponen que los paquetes preliminares funcionan según lo observado y excluyen cambios en la biblioteca y tiempos de revisión externa.

### P0 · Probar la compilación web y acordar responsabilidades · 1–2 jornadas

1. Clasificar el navegador como propuesta de `NEW_HOST` y `NEW_BUILD_UNIT`. Resolver el alcance del puente Python antes de incorporarlo. Seguir las guías de política de proyecto y contexto de arquitectura, registrar la decisión aceptada y actualizar la política, los contratos, las instrucciones locales y las comprobaciones afectadas junto con la implementación. Conservar la responsabilidad del validador.
2. La autovalidación actual usa el adaptador Python. Proponer un ámbito de validación .NET propio para la interfaz, con su política y una comprobación de CI junto a la de la raíz. Demostrar que se detectan el proyecto real y una referencia no autorizada en un caso negativo. Resolver cualquier falta de cobertura antes de integrar el host. La comprobación Python por sí sola deja C# sin verificar.
3. Publicar una pantalla que abra un informe real y lo muestre en una cuadrícula ordenable. Medir carga inicial, tamaño comprimido y filtrado con datos grandes. Probar navegación por teclado y un diálogo en Chromium, Firefox y WebKit. Comprobar que la cuadrícula, el árbol, los diálogos y las capas superpuestas usan los tokens de `modern` y que los colores de estado y el foco cumplen el contraste WCAG AA. Registrar problemas de la versión preliminar y acordar presupuestos de rendimiento a partir de las medidas.

### P1 · Explorar un informe · 2–3 jornadas

Construir primero el visor independiente. Mostrar proyecto, revisión, fecha, versión y cobertura de observación sobre los seis contadores de estado. Al pulsar un contador se filtra la tabla. Al seleccionar una fila se abren el ámbito, mensaje, evidencia, referencia y posible revisión o excepción. Ofrecer etiquetas en español e inglés y conservar identificadores y evidencias originales. Comparar por regla y ámbito, usando huellas exactas cuando existan. Señalar coincidencias ambiguas.

**Prueba de salida.** Abrir los tres informes de la sección 6 sin conexión con AAK. Los totales coinciden con la CLI. Ante un archivo dañado o incompatible, explicar cómo proceder. Mostrar el texto importado como texto. Ningún informe sale del navegador.

### P2 · Validar el repositorio seleccionado · 3–4 jornadas

Implementar `aak studio` para iniciar AAK Studio en el directorio actual. Admitir `aak studio --root PATH` para seleccionar otro repositorio. Escuchar en la interfaz local con un puerto estable para sesiones persistentes o uno efímero para sesiones temporales. Imprimir la URL y permitir un cierre limpio. Servir los archivos precompilados y las operaciones versionadas descritas abajo. Usar la CLI con argumentos fijos y salida estructurada o extraer una función compartida cuando se necesiten datos en memoria. Permitir una validación activa por sesión. Mostrar progreso, tiempo agotado, cancelación y reintento. Evitar que una respuesta tardía sustituya una selección posterior.

**Prueba de salida.** Con el mismo repositorio y las mismas entradas, reproducir el código de salida, los hallazgos, las huellas y la revisión de la CLI. Distinguir errores de configuración. Si se detiene el servicio, mantener el último informe visible y marcar la desconexión. Sin cambios en archivos versionados ni escritura implícita de índices.

### P3 · Explorar arquitectura e impacto directo · 3–5 jornadas

Usar `build_index` en memoria. Comenzar con un grafo de proyectos en SVG y una tabla accesible de dependencias. Agrupar por responsable declarado, distinguir permisos declarados de referencias observadas y mostrar proveedor, resolución y confianza. Mostrar aparte las relaciones de código sin resolver. En grafos grandes, expandir un nodo cada vez. Al seleccionar una ruta, consultar sus consumidores directos mediante `context impact`. Vincular una infracción solo cuando lo respalde la evidencia del motor.

**Prueba de salida.** Contrastar nodos, relaciones y consumidores directos con la misma instantánea de AAK. Reproducir una dependencia inválida y una observación parcial. Si cambia la revisión o alguna entrada, marcar los resultados como desactualizados y exigir una actualización antes de cruzarlos. Las lagunas de evidencia deben quedar visibles.

### P4 · Distribuir el MVP de consulta · 2–3 jornadas

Publicar el paquete WASM en CI y distribuir los recursos como paquete opcional de la misma versión mediante el extra propuesto `agentic-architecture-kit[ui]`. Mantener el comando de inicio `aak studio` en el kit. Probar la instalación desde una rueda de Python fuera del repositorio y sin SDK, así como la ausencia de recursos y las versiones incompatibles. Servir WASM con su tipo MIME correcto. Documentar arranque, diagnóstico y uso sin conexión en ambos idiomas. Verificar que la instalación de consola sigue siendo independiente.

**Estimación del MVP de P0 a P4 en conjunto, 11–17 jornadas.** Publicar cuando el recorrido de la sección 1 funcione desde una instalación empaquetada y pasen las pruebas de la sección 6.

## 4. Propuesta de API local v1

| Operación bajo `/api/v1` | Responsabilidad y comportamiento |
| --- | --- |
| `GET /session` | Devolver proyecto, revisión, versión, operaciones disponibles y estado de observación. Nunca devolver credenciales. |
| `POST /validations` | Iniciar la validación estricta por defecto. Admitir una base Git opcional validada. Devolver un identificador de ejecución limitado a la sesión. |
| `GET /validations/{id}` · `DELETE /validations/{id}` | Consultar estado e informe original o cancelar la operación activa. Conservar en memoria los dos últimos resultados completados. |
| `GET /rules/{rule}` | Usar `aak explain RULE --format json` con una regla del catálogo. Identificar la explicación como actual cuando difiera de la instantánea importada. |
| `GET /architecture` | Entregar responsables y política declarados junto con proyectos, dependencias y procedencia observados. Incluir revisión e identidad de las entradas. |
| `POST /impact` | Admitir únicamente una ruta relativa del repositorio incluida en la vista actual. Devolver impacto directo con procedencia. |

Preservar `summary`, `results`, `repositoryRevision`, `generatedAt`, `toolVersion`, los metadatos de observación y las huellas. Versionar por separado el formato de la API. Los códigos 0 y 1 devuelven informes válidos. El 2 indica un error de configuración. Distinguir fallos de transporte, espera agotada, JSON inválido y cancelación. Una respuesta vacía nunca significa éxito.

Fijar la raíz al arrancar. Restringir HTTP al equipo local, verificar Host y origen, exigir un secreto por sesión en la API y rechazar solicitudes de otros orígenes. Mantener los secretos fuera de registros y almacenamiento persistente. Servir únicamente recursos empaquetados. Rechazar rutas o enlaces que salgan de la raíz, comandos arbitrarios y argumentos libres de la CLI. Limitar tamaño, salida y duración. Nunca iniciar un proveedor a partir de datos importados.

## 5. Administración después del MVP

| Entrega | Resultado para el usuario | Prueba de aceptación | Estimación |
| --- | --- | --- | --- |
| P5 · Tareas y evidencias | Elegir una tarea conocida y su plan original. Mostrar `checkpoint status`, `verify`, próximo objetivo, riesgos y pruebas registradas en una línea temporal. | Señalar planes ausentes, estados obsoletos y pruebas fallidas. La consulta no crea un recibo de reanudación ni presupone actividad en vivo. | 2–3 jornadas |
| P6 · Editor de políticas | Empezar por un formulario de áreas funcionales de un módulo. Ampliar a proyectos y permisos de dependencia tras asegurar la primera edición. | Previsualizar un cambio válido, rechazar uno inválido, preservar campos desconocidos, detectar una edición concurrente y recuperar el original si falla la escritura. | 4–6 jornadas |
| P7 · Revisiones y excepciones | Mostrar revisiones pendientes, huellas exactas, caducidad y autoridad. Preparar una plantilla de revisión o un borrador de excepción. | Una revisión obsoleta sigue pendiente. Una excepción conserva `WAIVED`. Sin autoaprobación ni integración automática. | 2–4 jornadas |
| P8 · Configuración de proyectos | Guiar la inicialización o adopción paso a paso. Arrancar la sesión en el directorio de destino. Previsualizar con `adopt --dry-run` o ejecutar `init` en un directorio temporal aislado para proyectos nuevos. | Revisar los archivos previstos antes de aplicar. Conservar el trabajo existente ante conflictos. Validar el proyecto final. | 3–5 jornadas |

**Protocolo de escritura para P6–P8.** Habilitar explícitamente la edición en la sesión. Preparar una propuesta vinculada a las huellas de los originales. Validar de forma aislada el esquema y la arquitectura frente a una revisión base. Mostrar diferencias, hallazgos modificados y decisiones necesarias. Exigir confirmación explícita y la autoridad correspondiente. Volver a comprobar los archivos justo antes de escribir. Usar sustitución atómica para un archivo y una operación por etapas con recuperación para varios. Revalidar e informar de cualquier fallo. Nunca crear commits ni enviar cambios automáticamente. Mantener separadas las reglas portables, las políticas, las excepciones y las revisiones semánticas.

Después de P8, valorar una vista de varios proyectos que compare informes elegidos expresamente. Mantener la escritura limitada a un repositorio por sesión. La estimación excluye un servicio de control remoto y la migración del validador a WASM.

## 6. Verificación y continuidad

Generar casos de prueba con la copia local del kit. Registrar salida y código de retorno. Los valores siguientes se observaron en la revisión indicada. En futuras revisiones, comparar con la CLI fijada al ejecutar las pruebas.

```bash
python3 tools/aak.py validate --root . --format json --fail-on-review
python3 tools/aak.py validate --root examples/dotnet-valid --format json --fail-on-review
python3 tools/aak.py validate --root examples/dotnet-invalid --format json --fail-on-review
```

| Raíz | FAIL | REVIEW_REQUIRED | Salida estricta |
| --- | ---: | ---: | ---: |
| `.` | 0 | 0 | 0 |
| `examples/dotnet-valid` | 0 | 1 | 1 |
| `examples/dotnet-invalid` | 2 | 1 | 1 |

- Añadir casos de `WAIVED`, `REVIEWED`, `NOT_APPLICABLE`, configuración inválida, cambios sin confirmar y observación truncada. Repetir el ejemplo válido sin modo estricto. La revisión pendiente debe seguir visible aunque cambie el código de salida.
- Probar el contrato y aislamiento del puente Python. Probar filtros, comparaciones y proyecciones del grafo en C#. Usar Playwright sobre los archivos publicados para verificar el recorrido completo, accesibilidad, desconexión, datos obsoletos y conflictos de edición. Comparar carga, tamaño y filtrado con los presupuestos de P0.
- En CI conservar la suite Python, la comprobación de sintaxis y la validación estricta de arquitectura con la base de la solicitud de cambios. Añadir la validación .NET independiente, publicación en Release, pruebas de navegador e instalación limpia. Un fallo de instalación de la interfaz opcional debe dejar operativa la CLI.
- Para implementar en varias sesiones, seguir `python3 tools/aak.py guide long-running-execution`. Usar la tarea `AAK-WASM-UI` y el plan inmutable `docs/AAK_WASM_UI_IMPLEMENTATION_PLAN.md`. Registrar pruebas y decisiones en cada relevo. Recuperar el plan original y el último checkpoint antes de continuar.
