# Sincronizador Pygora Bebop

Sincronizador de carpetas para Windows. Cada PC mantiene su carpeta local y la nube de Pygora al día, aunque la ventana de Pygora esté cerrada.

## Instalación

1. Descarga `PygoraSyncAgent.exe` desde [el último release](https://github.com/franzeco333/sincronizador-pygora-bebop/releases/latest).
2. Descarga desde Pygora el JSON privado de la nube para ese PC.
3. Ejecuta el `.exe` normalmente, sin permisos de administrador, y sigue el asistente para elegir el JSON y la carpeta local.
4. El sincronizador se instala en el perfil de Windows, se inicia al entrar a esa cuenta y aparece junto al reloj. Conserva la configuración al actualizarse.

## Sincronización y transferencias

El sincronizador revisa la nube cada pocos segundos. Los archivos se descargan y suben en segundo plano; las notificaciones propias de Pygora muestran el nombre y una barra real de progreso, y pueden quedar detrás de otras ventanas. Al cancelar una transferencia, el archivo queda marcado con `%` y deja de intentarse automáticamente. Desde Pygora se puede volver a intentar o eliminarlo. Los archivos con extensión `.tmp` nunca se sincronizan; los temporales antiguos `.pygora-tmp` se limpian.

El menú del icono permite abrir o enfocar Pygora, abrir la carpeta de destino, revisar o cambiar el vínculo, buscar actualizaciones, pausar o salir. Las notificaciones de transferencias pueden abrir el archivo correspondiente en Pygora.

## Actualizaciones

De lunes a viernes, entre las 8:00 y las 17:30 según la hora local del PC, comprueba releases nuevos de GitHub cada 10 minutos. Verifica el SHA-256 publicado y actualiza su copia dentro de `%LOCALAPPDATA%` sin privilegios de administrador. También se puede buscar una actualización desde el menú.

## Publicar una versión

El flujo de GitHub Actions compila el ejecutable para la etiqueta `vX.Y.Z` y lo adjunta al release. Para compilar localmente, ejecuta `build.ps1 -Version X.Y.Z`; el ejecutable y el SHA-256 quedan en `dist/`.

El ejecutable no contiene configuraciones, claves ni datos de nube. No desactives el antivirus; si muestra una alerta, conserva el mensaje para poder identificar el archivo afectado.
