#!/usr/bin/env bash
# 0.10.3-dev 逻辑回归：SwipeMotion / CollapsedDragGesture / PocketGeometry（32 项）
# 用法：bash run.sh   （需要 dotnet 8 SDK，非 Windows 机器上路径用 /usr/share/dotnet8/dotnet）
set -euo pipefail
cd "$(dirname "$0")"
"${DOTNET_BIN:-dotnet}" run -c Release --project pockettest.csproj
