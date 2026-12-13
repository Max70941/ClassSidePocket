#!/usr/bin/env bash
# 0.11.0.0-dev.1 PockAi 无头渲染测试：真实实例化 PockAiCard（Avalonia Headless + Skia），
# 验证 XAML 加载、布局渲染、门槛矩阵、放大 / AskUser / 思考气泡 / 拖拽遮罩 / PIN 锁等交互逻辑，
# 并输出截图到指定目录。
# 用法：bash run.sh [输出目录]（默认 /workspace/PockAi渲染预览）
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
OUT="${1:-/workspace/PockAi渲染预览}"

echo "==> 构建主项目（Release）"
dotnet build "$ROOT/ClassSidePocket.csproj" -c Release -v q --nologo

echo "==> 构建并运行无头渲染测试"
dotnet run --project "$ROOT/verification/headless" -c Release -- "$OUT"
