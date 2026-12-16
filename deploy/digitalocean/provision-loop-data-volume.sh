#!/usr/bin/env bash
# Use when no DigitalOcean block volume is attached (small droplets / first test).
# Creates a loop-mounted ext4 at /var/lib/tradewithbeast so systemd + Production checks pass.
set -euo pipefail

DATA_ROOT="${TWB_DATA_ROOT:-/var/lib/tradewithbeast}"
IMAGE="${TWB_LOOP_IMAGE:-/var/lib/twb-data.img}"
SIZE_GB="${TWB_LOOP_SIZE_GB:-8}"

if [[ "${EUID:-$(id -u)}" -ne 0 ]]; then
  echo "ERROR: Run as root (sudo bash $0)" >&2
  exit 1
fi

if mountpoint -q "${DATA_ROOT}" 2>/dev/null; then
  echo "Already mounted: ${DATA_ROOT}"
  mountpoint "${DATA_ROOT}"
  exit 0
fi

if [[ ! -f "${IMAGE}" ]]; then
  echo "Creating ${SIZE_GB}G loop image at ${IMAGE} ..."
  fallocate -l "${SIZE_GB}G" "${IMAGE}" || dd if=/dev/zero of="${IMAGE}" bs=1M count=$((SIZE_GB * 1024)) status=progress
  mkfs.ext4 -F -L twb-data "${IMAGE}"
fi

mkdir -p "${DATA_ROOT}"
if ! grep -q "${IMAGE}" /etc/fstab 2>/dev/null; then
  echo "${IMAGE} ${DATA_ROOT} ext4 loop,defaults 0 2" >> /etc/fstab
fi
mount "${DATA_ROOT}"
mkdir -p "${DATA_ROOT}/backups"
chown -R twb:twb "${DATA_ROOT}" 2>/dev/null || true
echo "VERIFY: $(mountpoint "${DATA_ROOT}")"