# Sincronizador Pygora Bebop

Aplicación de bandeja de Windows que mantiene sincronizada una carpeta local con una nube de Pygora Bebop.

## Uso

1. Descarga `PygoraSyncAgent.exe` desde [el último release](https://github.com/franzeco333/sincronizador-pygora-bebop/releases/latest).
2. Abre el ejecutable. Se instala para la cuenta actual en `%LOCALAPPDATA%\Baskam\PygoraSync` y detecta el JSON de configuración en Descargas.
3. Elige la carpeta local. La configuración se conserva al actualizar.

El sincronizador se registra para iniciar al entrar a Windows y queda accesible desde el menú Inicio. De lunes a viernes, entre las 8:00 y las 17:30 según la hora local del PC, comprueba releases nuevos de GitHub cada 10 minutos, verifica SHA-256 y actualiza su copia dentro de `%LOCALAPPDATA%` sin privilegios de administrador. Los avisos aparecen en una ventana propia en la esquina inferior derecha y usan el sonido de Windows. Otras ventanas pueden cubrirlos.

## Compilar

En Windows con .NET Framework instalado, ejecuta:

```powershell
./build.ps1 -Version 1.0.6
```

El ejecutable y el checksum quedan en `dist/`. Para publicar una versión, actualiza la versión de la aplicación, crea una etiqueta `vX.Y.Z` y súbela. GitHub Actions compila el ejecutable y lo adjunta al release.

La aplicación descarga únicamente releases publicados en este repositorio. No incluye archivos JSON de configuración, claves ni datos de nube.
