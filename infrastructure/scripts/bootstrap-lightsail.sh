#!/usr/bin/env bash
# ==============================================================================
# AgriDrone — AWS Lightsail Host Bootstrap Script
# Target OS: Ubuntu 24.04 LTS (x86_64) on AWS Lightsail
# Usage: sudo ./bootstrap-lightsail.sh
# ==============================================================================

set -euo pipefail

echo "===> [1/6] Updating system packages and installing prerequisites..."
export DEBIAN_FRONTEND=noninteractive
apt-get update
apt-get upgrade -y
apt-get install -y ca-certificates curl gnupg jq git unzip fail2ban ufw

# Set Timezone
timedatectl set-timezone Asia/Bangkok
echo "Timezone configured: $(timedatectl show --property=Timezone --value)"

echo "===> [2/6] Configuring 8 GB Swapfile for memory safety..."
if [ ! -f /swapfile ]; then
    # Allocate 8GB swap for 2GB-4GB RAM instances
    fallocate -l 8G /swapfile || dd if=/dev/zero of=/swapfile bs=1M count=8192
    chmod 600 /swapfile
    mkswap /swapfile
    swapon /swapfile
    if ! grep -q '^/swapfile ' /etc/fstab; then
        echo '/swapfile none swap sw 0 0' >> /etc/fstab
    fi

    # Kernel tuning for swap behavior
    cat <<EOF > /etc/sysctl.d/99-agridrone-swap.conf
vm.swappiness=15
vm.vfs_cache_pressure=50
EOF
    sysctl --system >/dev/null
    echo "Swapfile created and activated successfully."
else
    echo "Swapfile already exists. Skipping."
fi
swapon --show

echo "===> [3/6] Installing official Docker Engine & Docker Compose plugin..."
if ! command -v docker &> /dev/null; then
    install -m 0755 -d /etc/apt/keyrings
    curl -fsSL https://download.docker.com/linux/ubuntu/gpg -o /etc/apt/keyrings/docker.asc
    chmod a+r /etc/apt/keyrings/docker.asc

    # shellcheck disable=SC1091
    VERSION_CODENAME="$(. /etc/os-release && echo "${VERSION_CODENAME}")"
    echo \
      "deb [arch=$(dpkg --print-architecture) signed-by=/etc/apt/keyrings/docker.asc] https://download.docker.com/linux/ubuntu \
      ${VERSION_CODENAME} stable" | \
      tee /etc/apt/sources.list.d/docker.list > /dev/null

    apt-get update
    apt-get install -y docker-ce docker-ce-cli containerd.io docker-buildx-plugin docker-compose-plugin
    systemctl enable --now docker
    echo "Docker installed successfully: $(docker --version)"
else
    echo "Docker is already installed: $(docker --version)"
fi

echo "===> [4/6] Setting up runtime users and /opt/agridrone directory layout..."
if ! id -u deploy &>/dev/null; then
    useradd -m -s /bin/bash -U deploy
    echo "User 'deploy' created."
fi
usermod -aG docker deploy
if id -u ubuntu &>/dev/null; then
    usermod -aG docker ubuntu
fi

INSTALL_DIR="/opt/agridrone"
install -d -m 0755 -o deploy -g deploy "${INSTALL_DIR}"
install -d -m 0700 -o deploy -g deploy "${INSTALL_DIR}/secrets"
install -d -m 0755 -o deploy -g deploy "${INSTALL_DIR}/backups"
install -d -m 0755 -o deploy -g deploy "${INSTALL_DIR}/releases"
install -d -m 0755 -o deploy -g deploy "${INSTALL_DIR}/scripts"
install -d -m 0755 -o deploy -g deploy "${INSTALL_DIR}/infrastructure/caddy"

echo "Directory structure created under ${INSTALL_DIR}"

echo "===> [5/6] Hardening UFW firewall on host..."
# Notice: Lightsail also has an external cloud firewall (Networking tab)
ufw default deny incoming
ufw default allow outgoing
ufw allow 22/tcp comment 'SSH'
ufw allow 80/tcp comment 'HTTP (Caddy)'
ufw allow 443/tcp comment 'HTTPS (Caddy)'
ufw allow 443/udp comment 'HTTP/3 QUIC (Caddy)'
ufw --force enable

echo "===> [6/6] Bootstrap completed successfully!"
echo "Next steps:"
echo "1. (If GHCR packages are private) Log in to GHCR as root (used by sudo deploy.sh):"
echo "   echo '<GITHUB_PAT_READ_PACKAGES>' | sudo docker login ghcr.io -u <GITHUB_USER> --password-stdin"
echo "2. Create production secrets file at /opt/agridrone/secrets/.env.production (chmod 0600)"
echo "3. Copy compose.production.yaml, infrastructure/caddy/Caddyfile, and infrastructure/scripts/*.sh into /opt/agridrone/"
echo "   (or trigger GitHub Actions CD workflow which syncs them automatically)"
echo "4. Run: sudo /opt/agridrone/scripts/deploy.sh <GIT_SHA_OR_TAG>"
echo "5. (Recommended) Enable daily 01:00 DB backup cron:"
echo "   echo '0 1 * * * root /opt/agridrone/scripts/backup.sh >> /var/log/agridrone-backup.log 2>&1' | sudo tee /etc/cron.d/agridrone-backup"
