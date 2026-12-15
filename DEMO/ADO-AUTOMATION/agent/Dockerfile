FROM ubuntu:24.04

ARG DEBIAN_FRONTEND=noninteractive
ENV AZURE_EXTENSION_DIR=/opt/az-extensions

RUN apt-get update \
    && apt-get install -y --no-install-recommends \
        ca-certificates \
        curl \
        docker.io \
        git \
        gnupg \
        jq \
        libicu-dev \
        lsb-release \
        tar \
        unzip \
        xz-utils \
    && rm -rf /var/lib/apt/lists/*

RUN mkdir -p /opt/bootstrap \
    && curl -fsSL https://packages.microsoft.com/config/ubuntu/24.04/packages-microsoft-prod.deb \
        -o /opt/bootstrap/packages-microsoft-prod.deb \
    && dpkg -i /opt/bootstrap/packages-microsoft-prod.deb \
    && apt-get update \
    && apt-get install -y --no-install-recommends powershell \
    && curl -fsSL https://dot.net/v1/dotnet-install.sh -o /opt/bootstrap/dotnet-install.sh \
    && bash /opt/bootstrap/dotnet-install.sh \
        --channel 10.0 \
        --install-dir /usr/share/dotnet \
        --no-path \
    && ln -s /usr/share/dotnet/dotnet /usr/local/bin/dotnet \
    && dotnet --list-sdks | grep -q '^10\.' \
    && rm -rf /opt/bootstrap /var/lib/apt/lists/*

RUN curl -fsSL https://aka.ms/InstallAzureCLIDeb | bash \
    && curl -fsSL https://apt.releases.hashicorp.com/gpg \
        | gpg --dearmor -o /usr/share/keyrings/hashicorp-archive-keyring.gpg \
    && echo 'deb [signed-by=/usr/share/keyrings/hashicorp-archive-keyring.gpg] https://apt.releases.hashicorp.com noble main' \
        > /etc/apt/sources.list.d/hashicorp.list \
    && apt-get update \
    && apt-get install -y --no-install-recommends terraform \
    && rm -rf /var/lib/apt/lists/*

RUN --mount=type=secret,id=pip_index_url \
    mkdir -p "$AZURE_EXTENSION_DIR" \
    && if [ -s /run/secrets/pip_index_url ]; then export PIP_INDEX_URL="$(cat /run/secrets/pip_index_url)"; fi \
    && az extension add --name azure-devops \
    && chmod -R a+rX "$AZURE_EXTENSION_DIR" \
    && curl -fsSL https://github.com/Azure/bicep/releases/latest/download/bicep-linux-x64 \
        -o /usr/local/bin/bicep \
    && KUBECTL_VERSION="$(curl -fsSL https://dl.k8s.io/release/stable.txt)" \
    && curl -fsSL "https://dl.k8s.io/release/${KUBECTL_VERSION}/bin/linux/amd64/kubectl" \
        -o /usr/local/bin/kubectl \
    && KUSTOMIZE_TAG="$(curl -fsSL https://api.github.com/repos/kubernetes-sigs/kustomize/releases/latest \
        | jq -r .tag_name)" \
    && KUSTOMIZE_VERSION="${KUSTOMIZE_TAG#kustomize/}" \
    && curl -fsSL "https://github.com/kubernetes-sigs/kustomize/releases/download/${KUSTOMIZE_TAG}/kustomize_${KUSTOMIZE_VERSION}_linux_amd64.tar.gz" \
        | tar -xz -C /usr/local/bin kustomize \
    && curl -fsSL https://raw.githubusercontent.com/aquasecurity/trivy/main/contrib/install.sh \
        | sh -s -- -b /usr/local/bin \
    && chmod 0755 /usr/local/bin/bicep /usr/local/bin/kubectl /usr/local/bin/kustomize /usr/local/bin/trivy \
    && rm -rf /root/.azure /root/.cache

RUN useradd --create-home --shell /bin/bash agent \
    && mkdir -p /azp \
    && AGENT_VERSION="$(curl -fsSL https://api.github.com/repos/microsoft/azure-pipelines-agent/releases/latest \
        | jq -r '.tag_name | ltrimstr("v")')" \
    && curl -fsSL "https://download.agent.dev.azure.com/agent/${AGENT_VERSION}/vsts-agent-linux-x64-${AGENT_VERSION}.tar.gz" \
        | tar -xz -C /azp \
    && chown -R agent:agent /azp

COPY --chown=agent:agent start.sh /azp/start.sh
RUN chmod 0755 /azp/start.sh

USER agent
WORKDIR /azp
ENTRYPOINT ["./start.sh"]
