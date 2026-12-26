#!/system/bin/sh
# ComputerMcp KernelSU / Magisk / APatch installer hook

SKIPUNZIP=0

ABI=$(getprop ro.product.cpu.abi)
if [ "$ABI" != "arm64-v8a" ]; then
  abort "! ComputerMcp requires arm64-v8a (detected: $ABI)"
fi

ui_print "- Installing ComputerMcp Gateway (arm64-v8a)..."

DATA_ROOT="/data/adb/computer-mcp"
mkdir -p "$DATA_ROOT/data" "$DATA_ROOT/logs" "$DATA_ROOT/tmp"

set_perm_recursive "$MODPATH" 0 0 0755 0644
set_perm "$MODPATH/service.sh" 0 0 0755
set_perm "$MODPATH/action.sh" 0 0 0755
set_perm "$MODPATH/uninstall.sh" 0 0 0755
if [ -f "$MODPATH/bin/ComputerMcp" ]; then
  set_perm "$MODPATH/bin/ComputerMcp" 0 0 0755
fi
for so in "$MODPATH"/bin/*.so; do
  [ -f "$so" ] && set_perm "$so" 0 0 0644
done

# Generate default gateway.json on first install (preserve existing on upgrade)
CFG_FILE="$DATA_ROOT/gateway.json"
if [ ! -f "$CFG_FILE" ]; then
  cat > "$CFG_FILE" <<'EOF'
{
  "listen": "127.0.0.1:8090",
  "externalUrl": "http://127.0.0.1:8090",
  "dataDir": "/data/adb/computer-mcp/data",
  "auditLogPath": "/data/adb/computer-mcp/logs/audit.jsonl",
  "computerRoutePath": "/computer",
  "routes": []
}
EOF
  chmod 0600 "$CFG_FILE"
  ui_print "- Created default config: $CFG_FILE"
else
  ui_print "- Preserved existing config: $CFG_FILE"
fi

# Generate random OAuth password on first install (preserve existing on upgrade)
ENV_FILE="$DATA_ROOT/.env.local"
if [ ! -f "$ENV_FILE" ]; then
  RAND_PW=$(tr -dc 'A-Za-z0-9' < /dev/urandom | head -c 20)
  [ -z "$RAND_PW" ] && RAND_PW="cmcp_$(date +%s)"
  printf 'COMPUTER_MCP_GATEWAY_PASSWORD=%s\n' "$RAND_PW" > "$ENV_FILE"
  chmod 0600 "$ENV_FILE"
  ui_print "- Generated OAuth gateway password in $ENV_FILE"
  ui_print "  (Open KernelSU WebUI or view .env.local to retrieve it)"
else
  ui_print "- Preserved existing credentials: $ENV_FILE"
fi

ui_print "- Installation complete. Reboot to start ComputerMcp automatically."
ui_print "- Control UI: http://127.0.0.1:8090/ui"
