# The image for the gRPC terminal steps of tracks/rpc (server/TermSteps.cs): Debian 13 slim with
#   buf 1.75 (lint, breaking-change detection, format, build; the Buf CLI, Apache 2.0),
#   grpcurl 1.9 (curl for gRPC; FullStory, MIT),
#   protoc (the one grpcio-tools bundles, with the well-known types on its include path), and
#   dojo-grpcd, the example shop's catalog service: a real gRPC server (grpcio) with server reflection, the standard
#   health service and rich errors, on 127.0.0.1:50051, since a step's container has no network.
# Every download is checked against the publisher's checksum file. Built on first use, once.
FROM debian:trixie-slim

ARG BUF_VERSION=1.75.0
ARG GRPCURL_VERSION=1.9.4
ARG GRPCIO_VERSION=1.86.0

RUN printf '%s\n' 'path-exclude /usr/share/doc/*' 'path-include /usr/share/doc/*/copyright' \
      'path-exclude /usr/share/locale/*' 'path-exclude /usr/share/info/*' 'path-exclude /usr/share/man/*' > /etc/dpkg/dpkg.cfg.d/docker \
 && echo 'Acquire::Retries "5";' > /etc/apt/apt.conf.d/80-retries \
 && apt-get update \
 && DEBIAN_FRONTEND=noninteractive apt-get install -y --no-install-recommends \
      ca-certificates bash-completion curl sudo less git vim-tiny make jq tree file unzip procps psmisc python3 python3-venv \
 && rm -rf /var/lib/apt/lists/*

# buf publishes sha256.txt, grpcurl a checksums file, next to every release.
RUN set -e; cd /tmp \
 && get() { curl -fsSL --retry 5 -O "$1"; } \
 && get "https://github.com/bufbuild/buf/releases/download/v${BUF_VERSION}/buf-Linux-x86_64" \
 && get "https://github.com/bufbuild/buf/releases/download/v${BUF_VERSION}/sha256.txt" \
 && grep " buf-Linux-x86_64$" sha256.txt | sha256sum -c - \
 && install -m 755 buf-Linux-x86_64 /usr/local/bin/buf \
 && get "https://github.com/fullstorydev/grpcurl/releases/download/v${GRPCURL_VERSION}/grpcurl_${GRPCURL_VERSION}_linux_x86_64.tar.gz" \
 && get "https://github.com/fullstorydev/grpcurl/releases/download/v${GRPCURL_VERSION}/grpcurl_${GRPCURL_VERSION}_checksums.txt" \
 && grep " grpcurl_${GRPCURL_VERSION}_linux_x86_64.tar.gz$" "grpcurl_${GRPCURL_VERSION}_checksums.txt" | sha256sum -c - \
 && tar -xzf "grpcurl_${GRPCURL_VERSION}_linux_x86_64.tar.gz" -C /usr/local/bin grpcurl \
 && chmod 755 /usr/local/bin/grpcurl \
 && rm -rf /tmp/*

# grpcio for the example server, and grpcio-tools for its protoc (pip checks every wheel's hash from PyPI).
RUN python3 -m venv /opt/grpcd \
 && /opt/grpcd/bin/pip install --no-cache-dir --disable-pip-version-check \
      "grpcio==${GRPCIO_VERSION}" "grpcio-tools==${GRPCIO_VERSION}" "grpcio-reflection==${GRPCIO_VERSION}" \
      "grpcio-health-checking==${GRPCIO_VERSION}" "grpcio-status==${GRPCIO_VERSION}"

COPY catalog.proto dojo-grpcd dojo-bashrc dojo-linerc dojo-editor /usr/local/lib/dojo/
RUN sed -i 's/\r$//' /usr/local/lib/dojo/* \
 && mkdir -p /usr/local/lib/dojo/grpcd /usr/local/share/proto/shop/catalog/v1 \
 && cp /usr/local/lib/dojo/catalog.proto /usr/local/share/proto/shop/catalog/v1/catalog.proto \
 && cd /usr/local/lib/dojo/grpcd \
 && /opt/grpcd/bin/python -m grpc_tools.protoc -I/usr/local/share/proto --python_out=. --grpc_python_out=. shop/catalog/v1/catalog.proto \
 && mv shop/catalog/v1/catalog_pb2.py shop/catalog/v1/catalog_pb2_grpc.py . && rm -rf shop \
 && sed -i 's/^from shop.catalog.v1 import catalog_pb2/import catalog_pb2/' catalog_pb2_grpc.py \
 && install -m 755 /usr/local/lib/dojo/dojo-grpcd /usr/local/bin/dojo-grpcd \
 && install -m 755 /usr/local/lib/dojo/dojo-editor /usr/local/bin/dojo-editor \
 && printf '%s\n' '#!/bin/sh' '# protoc from grpcio-tools, with the well-known types (google/protobuf/*.proto) on the include path.' \
      'exec /opt/grpcd/bin/python -m grpc_tools.protoc -I"$(/opt/grpcd/bin/python -c "import grpc_tools, os; print(os.path.join(os.path.dirname(grpc_tools.__file__), \"_proto\"))")" "$@"' \
      > /usr/local/bin/protoc && chmod 755 /usr/local/bin/protoc \
 && touch /var/log/dojo-grpcd.log && chmod 666 /var/log/dojo-grpcd.log \
 && ln -s /usr/bin/vim.tiny /usr/local/bin/vim

# The learner: a normal user with password-less sudo; Git knows who "you" are (buf breaking compares against Git).
RUN useradd -m -s /bin/bash -G sudo learner \
 && echo 'learner ALL=(ALL) NOPASSWD:ALL' > /etc/sudoers.d/learner && chmod 440 /etc/sudoers.d/learner \
 && git config --system user.name "Dojo Learner" \
 && git config --system user.email "learner@dojo.local" \
 && git config --system init.defaultBranch main \
 && git config --system safe.directory '*' \
 && git config --system core.pager cat \
 && git config --system core.editor dojo-editor \
 && git config --system advice.detachedHead false \
 && mkdir -p /opt/dojo/files /opt/dojo/state \
 && for home in /root /home/learner; do echo '. /usr/local/lib/dojo/dojo-bashrc' >> $home/.bashrc; done

# BUF_CACHE_DIR in the home folder; no telemetry or update checks exist to switch off in buf or grpcurl.
ENV LANG=C.UTF-8 PAGER=cat GIT_PAGER=cat
WORKDIR /home/learner
CMD ["sleep", "infinity"]
