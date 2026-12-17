# OnTopReplica 3.5.1 — parche local (Hermes)

Cambios (solo locales, sin push a upstream):
- `Platforms/WindowsSeven.cs`: crea `NotificationIcon` en Windows 8/10/11 (antes no lo hacía), `HasTrayIcon = true`, `CloseForm` libera el icono.
- `Platforms/WindowsVista.cs` + `PlatformSupport.cs`: propiedad `HasTrayIcon`.
- `MainForm.cs`: override `OnFormClosing`; con `CloseReason.UserClosing` cancela el cierre y oculta a bandeja (`form.Hide()` vía WindowsVista). `ExitApplication()` para salir de verdad.
- `NotificationIcon.cs` / `MainForm_MenuEvents.cs`: la opción Cerrar (menú bandeja y menú contextual) llama a `ExitApplication()`.

Efecto: la X oculta a bandeja (la app sigue viva y el icono queda en el cajón de notificaciones con menú Abrir/Ventanas/Reset/Cerrar); salir solo desde Cerrar. En Win8+ se usa `form.Hide()`/`Show()` (antes `Opacity=0` en WindowsSeven).

## Compilar
Requiere MSBuild 2022 BuildTools y los paquetes NuGet extraídos en `packages/`:
- `Windows-Forms-Aero.3.0.1` (en `src/packages/Windows-Forms-Aero.3.0.1`)
- `Microsoft.NETFramework.ReferenceAssemblies.net47` (en `packages/ref47`)

```bash
MSB="/c/Program Files (x86)/Microsoft Visual Studio/2022/BuildTools/MSBuild/Current/Bin/MSBuild.exe"
"$MSB" src/OnTopReplica/OnTopReplica.csproj -p:Configuration=Release \
  -p:FrameworkPathOverride="C:\\Proyectos\\OnTopReplica-patch\\packages\\ref47\\build\\.NETFramework\\v4.7"
```

Salida: `src/OnTopReplica/bin/Release/OnTopReplica.exe`.
Instalado en `C:\Program Files (x86)\OnTopReplica\OnTopReplica\OnTopReplica.exe` (copia elevada).
Original upstream de la release: `orig/OnTopReplica-3.5.1-upstream.exe` (sha256 e4227dd2ecfc46be1e142bd394fbcab62e690a7434a7eaf4a42bf34307e7b1f1).

## Actualización 2: ventana origen minimizada (si sigue viva en el PiP)
Verificado que DWM Thumbnails deja de refrescar si el origen está minimizado u offscreen,
pero **sí** refresca si está con `WS_EX_LAYERED` y alpha 0 (invisible) o tapado.
`SourceWindowKeeper.cs` vigila el HWND clonado (timer 120 ms): al detectarlo minimizado
(`IsIconic`) lo restaura sin activar (`ShowWindow SW_SHOWNOACTIVATE`), le pone
`WS_EX_LAYERED` + alpha 0 + `WS_EX_TOOLWINDOW` y lo quita de la barra de tareas
(`ITaskbarList.DeleteTab`). El PiP sigue vivo aunque parezca minimizado.
Se restaura el estilo/alpha original y la pestaña al desasignar el thumbnail, cambiar de
ventana (SetThumbnail), ocultar la app a bandeja, cerrar o en el handler de crash.
Log: `Source window <hwnd> cloaked (kept live while minimized)` / `uncloaked`.
Mismo truco que usa WindowTop (que además usa WGC en vez de DWM thumbnails).
Límite: si la ventana origen es de otro proceso elevado (UIPI) `SetWindowLongPtr` falla y
se queda minimizada como antes.

## Actualización 3: backend WGC (Chrome/Electron sin superficie DWM)
Ventanas Chrome/Electron con `WS_EX_NOREDIRECTIONBITMAP` (p.ej. la PWA de Movistar Plus) salen
negras en DWM Thumbnails (solo se ve el marco). Añadido `WgcCapture.cs`: P/Invoke contra
`wgc_core.dll` (MIT, wgcapture; está en `src/OnTopReplica/lib/` y se copia al exe).
`ThumbnailPanel` inicia sesión WGC en `SetThumbnailHandle`, oculta el thumbnail DWM y dibuja
el frame WGC en `OnPaint` (recorte a cliente + región) con hilo de captura y timer UI.
Fallback a DWM si WGC no está soportado. Verificado con Chrome `<video>` local: PiP vivo
antes y después de minimizar (cloqueado). El instalador copia exe + wgc_core.dll.

## Estado final (2026-12-17)
- Render: **DWM Thumbnails** (el backend WGC se dejó sin activar: WGC devuelve negro con el
  vídeo protegido de Movistar). Verificado por el usuario: con DWM se ve el vídeo en el PiP
  y al minimizar sigue actualizando con el cloak (`SourceWindowKeeper`).
- Arranque automático: acceso directo `OnTopReplica.lnk` en la carpeta Inicio
  (`%APPDATA%\Microsoft\Windows\Start Menu\Programs\Startup`).
- WindowTop desinstalado, hosts sin `windowtop.info`, certificado Hermes MITM Root CA borrado
  y acceso directo `Renovar WindowTop.lnk` eliminado.
