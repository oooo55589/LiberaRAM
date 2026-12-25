# Libera RAM

Mini app para Windows que recorta la memoria que tus programas tienen en reposo, sin cerrarlos, y te avisa si alguno no para de crecer. Un solo archivo, sin instalación.

![Libera RAM](docs/app.png)

## Descargar

Baja `LiberaRAM.exe` desde [Releases](../../releases/latest) y ábrelo. No está firmado, así que Windows puede mostrar un aviso. En cada versión tienes su SHA-256 para comprobar el archivo.

## Qué hace

- **Liberar ahora:** pide a los programas en segundo plano que suelten la memoria que no usan en ese momento.
- **Liberar automáticamente:** cada los minutos que elijas, de 1 a 1440. Viene apagado.
- **Solo si la RAM pasa del 80 %:** evita liberar cuando no hace falta. Viene marcado.
- **Aviso de posible fuga:** marca los programas cuya memoria crece casi sin parar durante 10 minutos y te deja cerrarlos.

Con el modo automático, al cerrar la ventana la app sigue junto al reloj. Para salir del todo: clic derecho en su icono y **Salir**.

## Lo que conviene saber

- **No arregla las fugas de memoria.** Una fuga es un fallo del programa que la tiene: reiniciarlo devuelve la memoria, y solo quien lo hizo puede corregirlo.
- **Windows puede volver a cargar esa memoria**, y los programas pueden ir algo lentos al volver a ellos. No abuses del modo automático: entre 15 y 30 minutos es razonable.
- **No toca** el programa que estés usando, los que ocupan menos de 50 MB, ni VALORANT, Roblox, CS2, FiveM, Fortnite y sus sistemas antitrampas.
- **No arranca sola con Windows.**
- No pide permisos de administrador ni usa Internet. Guarda tus ajustes en `LiberaRAM.ini`, junto al programa.

## Compilar

No hace falta instalar nada: usa el compilador de C# que ya trae Windows.

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1 -Test
```

El resultado queda en `dist\LiberaRAM.exe`.

## Licencia

[MIT](LICENSE)
