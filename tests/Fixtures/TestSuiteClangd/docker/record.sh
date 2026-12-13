#!/usr/bin/env bash
# Runs inside the image. /fixture = TestSuiteClangd (read-only), /out = tests/Tests/TestData.
set -euo pipefail

# Work on a copy at a fixed path, so the recorded file URIs do not depend on the host. The build
# directory sits inside the fixture on purpose: moc output inside the source root is one of the cases.
rm -rf /work
mkdir -p /work
cp -r /fixture /work/TestSuiteClangd
rm -rf /work/TestSuiteClangd/build
cd /work/TestSuiteClangd

cmake -S . -B build -G Ninja -DCMAKE_BUILD_TYPE=Debug > /tmp/cmake.log
cmake --build build >> /tmp/cmake.log

clangd-indexer --executor=all-TUs --format=yaml build/compile_commands.json > /tmp/index.yaml 2> /tmp/indexer.log

python3 /usr/local/lib/clangd-fixture/filter_index.py /tmp/index.yaml "file:///work/" > /out/clangd-fixture-index.yaml

if [ -d /raw ]; then
    cp /tmp/index.yaml /raw/clangd-fixture-index.raw.yaml
fi

echo "clangd-indexer $(clangd-indexer --version | grep -o 'version [0-9.]*')"
echo "raw index: $(du -h /tmp/index.yaml | cut -f1), recorded: $(du -h /out/clangd-fixture-index.yaml | cut -f1)"
