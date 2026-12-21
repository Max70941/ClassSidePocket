#!/usr/bin/env bash
# 构建插件并产出两类互不掺杂的发布物（0.10.7-dev 起，代码与程序彻底分割）：
#   1. ClassSidePocket.cipx            —— 可安装的程序包：构建产物（dll 等）+ manifest + icon + LICENSE，无源码
#   2. ClassSidePocket-<版本>-source.zip —— 源码包：完整仓库源码 + 测试 + 文档，无构建产物
# 用法：bash package.sh [WITH_README=1]
#   WITH_README=1 —— 程序包附带 README.md（dev 试用包向收包人说明功能用；
#                    默认不带，「代码与程序分割」原则不变，正式发布保持默认）
set -euo pipefail

ROOT="$(cd "$(dirname "$0")" && pwd)"
OUT="$ROOT/bin/Release/net8.0"
VERSION="$(grep -E '^version:' "$ROOT/manifest.yml" | awk '{print $2}')"
SRCZIP="$ROOT/ClassSidePocket-${VERSION}-source.zip"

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

# 程序包准备：清掉旧打包方式残留的 src/ 与 README 副本（0.10.7-dev 起程序包不含源码与文档）
echo "==> 清理输出目录残留"
rm -rf "$OUT/src"
rm -f "$OUT/README.md"
for need in manifest.yml icon.png LICENSE; do
  if [ ! -f "$OUT/$need" ]; then
    echo "错误：构建输出缺少 $need（csproj 复制规则被改动？）" >&2
    exit 1
  fi
done
echo "    OK：manifest / icon / LICENSE 齐备，无源码残留"

# 防泄漏闸门：内部规划文档一律不得进入发布物（含蓝图 / 支线计划 / 交接记录）
echo "==> 校验发布物无内部计划文档"
if find "$ROOT" -maxdepth 1 \( -name '*蓝图*' -o -name '*计划*' -o -name 'HANDOFF*' \) | grep -q .; then
  echo "错误：仓库根发现内部计划文档，禁止打包。" >&2
  exit 1
fi
echo "    OK：无内部计划文档"

echo "==> 打程序包（cipx / zip）"
rm -f "$ROOT/ClassSidePocket.cipx" "$ROOT/ClassSidePocket.zip"
(cd "$OUT" && zip -q -r "$ROOT/ClassSidePocket.cipx" . -x 'publish/*' -x 'src/*' -x 'README.md')
# WITH_README=1（0.11.0.0-dev.1）：仅追加 README.md 本身；它引用的截图 GIF 不随包，
# 离线查看时图片链接失效属预期（收包人主要看文字说明）
if [ "${WITH_README:-0}" = "1" ]; then
  echo "==> 附带 README.md（WITH_README=1，仅 dev 试用包；截图 GIF 不随包）"
  (cd "$ROOT" && zip -q "$ROOT/ClassSidePocket.cipx" README.md)
fi
cp "$ROOT/ClassSidePocket.cipx" "$ROOT/ClassSidePocket.zip"

echo "==> 打源码包（source.zip）"
rm -f "$SRCZIP"
# 0.11.0.3-dev1：子目录里的构建产物（verification/headless/bin|obj）和崩溃转储（core.*）
# 之前会混进源码包（曾到 700MB+），这里一并排除。
(cd "$ROOT" && zip -q -r "$SRCZIP" . \
  -x 'bin/*' -x 'obj/*' -x '*/bin/*' -x '*/obj/*' \
  -x 'core.*' \
  -x '.git/*' -x '*/.git/*' -x 'verification/pr-workspace/*' \
  -x '*.cipx' -x '*.zip' -x 'preview.png')

echo "==> 校验程序包不含源码 / 文档"
# WITH_README=1 时 README.md 显式放行，源码与 CHANGELOG 仍然禁止
if [ "${WITH_README:-0}" = "1" ]; then
  if unzip -l "$ROOT/ClassSidePocket.cipx" | grep -qE '\bsrc/|CHANGELOG'; then
    echo "错误：程序包里混入了源码或文档，代码与程序未分割干净。" >&2
    exit 1
  fi
else
  if unzip -l "$ROOT/ClassSidePocket.cipx" | grep -qE '\bsrc/|README|CHANGELOG'; then
    echo "错误：程序包里混入了源码或文档，代码与程序未分割干净。" >&2
    exit 1
  fi
fi
if unzip -l "$SRCZIP" | grep -qE 'bin/.*\.dll|\.git/'; then
  echo "错误：源码包里混入了构建产物或仓库数据库。" >&2
  exit 1
fi
echo "    OK：两类发布物互不掺杂"

echo "==> 完成"
ls -lh "$ROOT/ClassSidePocket.cipx" "$SRCZIP"
md5sum "$ROOT/ClassSidePocket.cipx" "$SRCZIP"
