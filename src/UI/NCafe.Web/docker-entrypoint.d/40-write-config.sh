#!/bin/sh
set -eu

: "${ADMIN_BASE_ADDRESS:?Set ADMIN_BASE_ADDRESS to the Admin API base address}"
: "${CASHIER_BASE_ADDRESS:?Set CASHIER_BASE_ADDRESS to the Cashier API base address}"
: "${BARISTA_BASE_ADDRESS:?Set BARISTA_BASE_ADDRESS to the Barista API base address}"

config=/usr/share/nginx/html/config.json
printf '{"adminBaseAddress":"%s","cashierBaseAddress":"%s","baristaBaseAddress":"%s"}\n' \
  "$ADMIN_BASE_ADDRESS" "$CASHIER_BASE_ADDRESS" "$BARISTA_BASE_ADDRESS" > "$config"
cat "$config"
