#!/usr/bin/env bash
# 构建插件并把「可安装的二进制 + 完整源码」一起打成 cipx / zip。
# 用法：bash package.sh
set -euo pipefail

ROOT="$(cd "$(dirname "$0")" && pwd)"
OUT="$ROOT/bin/Release/net8.0"

echo "==> 构建"
DOTNET_BIN="${DOTNET_BIN:-dotnet}"
"$DOTNET_BIN" build "$ROOT/ClassSidePocket.csproj" -c Release

# 防回归（0.10.5 翻车教训）：XamlIl 增量缓存损坏时，C# 部分会"成功"而 XAML 编译
# 被整个跳过，产出的 DLL 装上直接抛 "No precompiled XAML found"。这里强制校验
# 编译产物真的存在，缺失就失败退出，绝不打出一个坏包。
echo "==> 校验 XAML 编译产物"
if ! grep -q "CompiledAvaloniaXaml" "$OUT/ClassSidePocket.dll"; then
  echo "错误：DLL 里没有 Avalonia XAML 编译产物（CompiledAvaloniaXaml）。" >&2
  echo "多半是 XamlIl 增量缓存损坏，请执行 rm -rf obj bin 后重新打包。" >&2
  exit 1
fi
echo "    OK：CompiledAvaloniaXaml 存在"

echo "==> 把源码复制到输出目录的 src/"
rm -rf "$OUT/src"
mkdir -p "$OUT/src"
(
  cd "$ROOT"
  tar cf - \
    --exclude='bin' --exclude='obj' --exclude='preview.png' \
    --exclude='*.cipx' --exclude='*.zip' --exclude='verification' \
    --exclude='docs' --exclude='.git' \
    --exclude='*蓝图*' --exclude='*计划*' --exclude='HANDOFF*' \
    --exclude='*.md~' \
    .
) | (cd "$OUT/src" && tar xf -)

# 防泄漏闸门：内部规划文档一律不得进入发布包（含蓝图 / 支线计划 / 交接记录）
echo "==> 校验源码无内部计划文档"
if find "$OUT/src" -maxdepth 1 \( -name '*蓝图*' -o -name '*计划*' -o -name 'HANDOFF*' \) | grep -q .; then
  echo "错误：src/ 里发现了内部计划文档，禁止打包。" >&2
  exit 1
fi
echo "    OK：无内部计划文档"

echo "==> 打包"
rm -f "$ROOT/ClassSidePocket.cipx" "$ROOT/ClassSidePocket.zip"
(cd "$OUT" && zip -q -r "$ROOT/ClassSidePocket.cipx" . -x 'publish/*')
cp "$ROOT/ClassSidePocket.cipx" "$ROOT/ClassSidePocket.zip"

echo "==> 完成"
ls -lh "$ROOT/ClassSidePocket.cipx"
md5sum "$ROOT/ClassSidePocket.cipx"
