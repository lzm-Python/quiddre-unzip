#!/bin/sh
# Flatpak 启动器：把参数原样交给 /app/lib/quiddre-unzip 里的 Avalonia 程序
exec /app/lib/quiddre-unzip/QuiddreUnzipUi "$@"
