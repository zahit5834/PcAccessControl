#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "${SCRIPT_DIR}/.." && pwd)"
ENV_FILE="${REPO_ROOT}/.env"

FORCE=0
RUN_UP=0
SERVER_URL="http://156.233.71.74:5858"

for arg in "$@"; do
  case "$arg" in
    --force)
      FORCE=1
      ;;
    --up)
      RUN_UP=1
      ;;
    *)
      echo "Bilinmeyen parametre: $arg"
      echo "Kullanim: bash scripts/setup-server.sh [--up] [--force]"
      exit 1
      ;;
  esac
done

if [[ -f "${ENV_FILE}" && "${FORCE}" -ne 1 ]]; then
  echo "[INFO] .env dosyasi zaten mevcut: ${ENV_FILE}"
  echo "       Uzerine yazip yeni anahtar uretmek icin --force parametresini kullanin."
  exit 0
fi

gen_hex() {
  local num_bytes="$1"
  if command -v openssl >/dev/null 2>&1; then
    openssl rand -hex "${num_bytes}"
  elif command -v python3 >/dev/null 2>&1; then
    python3 -c "import secrets; print(secrets.token_hex(${num_bytes}))"
  else
    od -An -N "${num_bytes}" -tx1 /dev/urandom | tr -d ' \n'
  fi
}

gen_invite() {
  local raw
  raw="$(gen_hex 6 | tr '[:lower:]' '[:upper:]')"
  echo "EBV-${raw:0:4}-${raw:4:4}"
}

POSTGRES_PASSWORD="$(gen_hex 16)"
API_KEY="$(gen_hex 32)"
JWT_SIGNING_KEY="$(gen_hex 48)"
DEFAULT_AGENT_SECRET="$(gen_hex 24)"
BOOTSTRAP_INVITE_CODE="$(gen_invite)"

cat > "${ENV_FILE}" <<EOF
# PostgreSQL
POSTGRES_DB=pc_access_control
POSTGRES_USER=pcaccess
POSTGRES_PASSWORD=${POSTGRES_PASSWORD}

# Security (Otomatik uretildi)
API_KEY=${API_KEY}
JWT_SIGNING_KEY=${JWT_SIGNING_KEY}
BOOTSTRAP_INVITE_CODE=${BOOTSTRAP_INVITE_CODE}
ENFORCE_HMAC_SIGNATURE=true
MAX_ADMINS=5

# Windows Agent Bootstrap
DEFAULT_PC_ID=ev-oyun-pc
DEFAULT_MACHINE_NAME=EV-OYUN-PC
DEFAULT_AGENT_SECRET=${DEFAULT_AGENT_SECRET}
TIMEZONE_ID=Europe/Istanbul

# Apple Push Notification Service (APNs)
APNS_ENABLED=false
APNS_TEAM_ID=
APNS_KEY_ID=
APNS_BUNDLE_ID=com.zahit.pcaccesscontrol
APNS_P8_BASE64=
APNS_USE_SANDBOX=true
EOF

chmod 600 "${ENV_FILE}"

echo ""
echo "============================================================"
echo " .env dosyasi rastgele guclu anahtarlarla olusturuldu!"
echo "============================================================"
echo " Web Panel Adresi      : ${SERVER_URL}/"
echo " API_KEY               : ${API_KEY}"
echo " BOOTSTRAP_INVITE_CODE : ${BOOTSTRAP_INVITE_CODE}"
echo " DEFAULT_AGENT_SECRET  : ${DEFAULT_AGENT_SECRET}"
echo "------------------------------------------------------------"
echo " Windows 11 Kurulum Komutu (Yonetici PowerShell):"
echo ""
echo "   .\Install.ps1 \`"
echo "     -ServerUrl \"${SERVER_URL}\" \`"
echo "     -ApiKey \"${API_KEY}\" \`"
echo "     -PcId \"ev-oyun-pc\" \`"
echo "     -AgentSecret \"${DEFAULT_AGENT_SECRET}\" \`"
echo "     -MainUser \"MainUser\" \`"
echo "     -BrowserUser \"BrowserUser\""
echo "============================================================"
echo ""

if [[ "${RUN_UP}" -eq 1 ]]; then
  echo "[INFO] Docker Compose baslatiliyor..."
  cd "${REPO_ROOT}"
  docker compose up -d --build
  echo "[OK] Tamamlandi! Kontrol: curl ${SERVER_URL}/health"
else
  echo "Sunucuyu baslatmak icin:"
  echo "  cd ${REPO_ROOT} && docker compose up -d --build"
fi
