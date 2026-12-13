# Records tests/Tests/TestData/clangd-fixture-index.yaml from TestSuiteClangd. Run ../record.ps1, not this directly.
FROM ubuntu:24.04

ARG CLANGD_VERSION=23.1.0

RUN apt-get update \
 && DEBIAN_FRONTEND=noninteractive apt-get install -y --no-install-recommends \
        ca-certificates curl unzip cmake ninja-build g++ qt6-base-dev python3 \
 && rm -rf /var/lib/apt/lists/*

# clangd-indexer is not in the distribution packages; the indexing tools archive keeps bin/ and lib/clang/ together.
RUN curl -fsSL -o /tmp/clangd.zip \
        "https://github.com/clangd/clangd/releases/download/${CLANGD_VERSION}/clangd_indexing_tools-linux-${CLANGD_VERSION}.zip" \
 && unzip -q /tmp/clangd.zip -d /opt \
 && rm /tmp/clangd.zip \
 && ln -s /opt/clangd_*/bin/clangd-indexer /usr/local/bin/clangd-indexer \
 && clangd-indexer --version

COPY record.sh filter_index.py /usr/local/lib/clangd-fixture/
RUN sed -i 's/\r$//' /usr/local/lib/clangd-fixture/*

ENTRYPOINT ["bash", "/usr/local/lib/clangd-fixture/record.sh"]
