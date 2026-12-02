# The image for Azure "terminal" lesson steps (server/TermSteps.cs, tracks/azure). There is no Azure subscription and
# a step's container has no network, so everything here works offline and is the real tool:
#   - Azure CLI 2.93 (the official Debian package from packages.microsoft.com): az bicep, az config, --query/-o,
#     and az storage against Azurite. Commands that need a signed-in subscription say "Please run 'az login'".
#   - Bicep CLI 0.49.2 (the official release binary, checked against its published SHA-256) on PATH, and az is told
#     to use it (AZURE_BICEP_USE_BINARY_FROM_PATH) instead of downloading its own: build, lint, format, decompile,
#     build-params. Local modules work; registry modules (br:...) need a network and do not.
#   - Azurite 3.38 (the official storage emulator, from npm): Blob, Queue and Table endpoints on 127.0.0.1, so SAS
#     tokens, shared keys, containers and blobs behave as the real service checks them. Scenarios start it with
#     dojo-azurite.
#   - dojo-arm FILE.bicep: the compiled resources as one flat JSON array (modules included), for the checks; dojo-lint:
#     bicep lint that fails on any warning; dojo-azparse SCRIPT: does the real az accept each command (it stops at
#     'Please run az login' only after parsing).
#   - kql: a small KQL interpreter written for the dojo (dojo-kql.py), over sample Log Analytics tables. It runs a
#     subset of the real language; it is not the Kusto engine (the Kusto emulator needs a separate EULA).
# Built on first use, once.
FROM debian:trixie-slim

ARG AZ_CLI_VERSION=2.93.0
ARG BICEP_VERSION=0.49.2
ARG BICEP_SHA256_X64=0ab9de90c2493f206f8281bae74f9ee2d5ed3605548dab1adf41fef185e1f7c5
ARG BICEP_SHA256_ARM64=48d8f152bd78c8848a41a07ac2d12b573306d9329fc961a85354a98a95cc275e
ARG AZURITE_VERSION=3.38.0

RUN printf '%s\n' 'path-exclude /usr/share/doc/*' 'path-include /usr/share/doc/*/copyright' \
      'path-exclude /usr/share/locale/*' 'path-exclude /usr/share/info/*' 'path-exclude /usr/share/man/*' > /etc/dpkg/dpkg.cfg.d/docker \
 && echo 'Acquire::Retries "5";' > /etc/apt/apt.conf.d/80-retries \
 && apt-get update \
 && DEBIAN_FRONTEND=noninteractive apt-get install -y --no-install-recommends \
      ca-certificates curl gnupg sudo less git jq tree file unzip zip procps psmisc iproute2 bind9-dnsutils \
      python3 libicu76 nodejs npm vim-tiny nano \
 && install -d -m 755 /etc/apt/keyrings \
 && curl -fsSL --retry 5 https://packages.microsoft.com/keys/microsoft.asc | gpg --dearmor -o /etc/apt/keyrings/microsoft.gpg \
 && printf '%s\n' 'Types: deb' 'URIs: https://packages.microsoft.com/repos/azure-cli/' 'Suites: bookworm' 'Components: main' \
      "Architectures: $(dpkg --print-architecture)" 'Signed-by: /etc/apt/keyrings/microsoft.gpg' > /etc/apt/sources.list.d/azure-cli.sources \
 && apt-get update \
 && DEBIAN_FRONTEND=noninteractive apt-get install -y --no-install-recommends "azure-cli=${AZ_CLI_VERSION}-1~bookworm" \
 && arch=$(dpkg --print-architecture) \
 && case "$arch" in amd64) b=x64; sum=$BICEP_SHA256_X64 ;; arm64) b=arm64; sum=$BICEP_SHA256_ARM64 ;; *) echo "no Bicep for $arch" >&2; exit 1 ;; esac \
 && curl -fsSL --retry 5 -o /usr/local/bin/bicep "https://github.com/Azure/bicep/releases/download/v${BICEP_VERSION}/bicep-linux-${b}" \
 && echo "$sum  /usr/local/bin/bicep" | sha256sum -c - \
 && chmod 755 /usr/local/bin/bicep \
 && npm install -g --no-audit --no-fund "azurite@${AZURITE_VERSION}" \
 && npm cache clean --force \
 && rm -rf /var/lib/apt/lists/* /root/.npm /tmp/*

# az reads its settings from AZURE_<SECTION>_<NAME>: use the Bicep on PATH, never look for a newer one, no telemetry,
# no survey prompts. Text output without colour reads well in the line-based terminal.
ENV AZURE_BICEP_USE_BINARY_FROM_PATH=true AZURE_BICEP_CHECK_VERSION=false AZURE_CORE_COLLECT_TELEMETRY=false \
    AZURE_CORE_SURVEY_MESSAGE=false AZURE_CORE_NO_COLOR=true AZURE_CORE_LOGIN_EXPERIENCE_V2=off \
    DOTNET_CLI_TELEMETRY_OPTOUT=1 LANG=C.UTF-8 PAGER=cat GIT_PAGER=cat
# Azurite's well-known development account (published by Microsoft, identical on every machine: not a secret), also in
# azurite.env. As image variables they are set in every shell, setup script, check and solution line.
ENV AZURITE_ACCOUNT=devstoreaccount1 \
    AZURITE_ACCOUNT_KEY=Eby8vdM02xNOcqFlqUwJPLlmEtlCDXJ1OUzFT50uSRZ6IFsuFq2UVErCz4I6tq/K1SZFPTOtr/KBHBeksoGMGw== \
    AZURITE_BLOB=http://127.0.0.1:10000/devstoreaccount1 \
    AZURITE_CONNECTION_STRING="DefaultEndpointsProtocol=http;AccountName=devstoreaccount1;AccountKey=Eby8vdM02xNOcqFlqUwJPLlmEtlCDXJ1OUzFT50uSRZ6IFsuFq2UVErCz4I6tq/K1SZFPTOtr/KBHBeksoGMGw==;BlobEndpoint=http://127.0.0.1:10000/devstoreaccount1;QueueEndpoint=http://127.0.0.1:10001/devstoreaccount1;TableEndpoint=http://127.0.0.1:10002/devstoreaccount1;"

# The learner: a normal user with password-less sudo. Warm az once for both users (it compiles its command index
# on first use), so the first command in a step is quick.
RUN useradd -m -s /bin/bash -G sudo learner \
 && echo 'learner ALL=(ALL) NOPASSWD:ALL' > /etc/sudoers.d/learner && chmod 440 /etc/sudoers.d/learner \
 && git config --system user.name "Dojo Learner" \
 && git config --system user.email "learner@dojo.local" \
 && git config --system init.defaultBranch main \
 && git config --system safe.directory '*' \
 && git config --system core.pager cat \
 && git config --system core.editor dojo-editor \
 && mkdir -p /opt/dojo/files /opt/dojo/state /opt/azurite \
 && az version -o none \
 && su learner -c 'az version -o none && az bicep version' \
 && bicep --version

COPY dojo-bashrc dojo-linerc dojo-editor dojo-azurite dojo-kql.py dojo-arm dojo-lint dojo-azparse azurite.env /usr/local/lib/dojo/
RUN sed -i 's/\r$//' /usr/local/lib/dojo/dojo-* /usr/local/lib/dojo/azurite.env \
 && install -m 755 /usr/local/lib/dojo/dojo-editor /usr/local/bin/dojo-editor \
 && install -m 755 /usr/local/lib/dojo/dojo-azurite /usr/local/bin/dojo-azurite \
 && install -m 755 /usr/local/lib/dojo/dojo-arm /usr/local/bin/dojo-arm && install -m 755 /usr/local/lib/dojo/dojo-lint /usr/local/bin/dojo-lint \
 && install -m 755 /usr/local/lib/dojo/dojo-azparse /usr/local/bin/dojo-azparse \
 && printf '#!/bin/sh\nexec python3 /usr/local/lib/dojo/dojo-kql.py "$@"\n' > /usr/local/bin/kql && chmod 755 /usr/local/bin/kql \
 && for home in /root /home/learner; do echo '. /usr/local/lib/dojo/dojo-bashrc' >> $home/.bashrc; done \
 && python3 /usr/local/lib/dojo/dojo-kql.py --self-test

WORKDIR /home/learner
CMD ["sleep", "infinity"]
