#!/system/bin/sh
# ComputerMcp KernelSU / Magisk late_start service script

MODDIR="${0%/*}"
DATA_ROOT="/data/adb/computer-mcp"
BIN_DIR="$MODDIR/bin"
BIN="$BIN_DIR/ComputerMcp"
CFG="$DATA_ROOT/gateway.json"
ENV_FILE="$DATA_ROOT/.env.local"
LOG_FILE="$DATA_ROOT/logs/gateway.log"
PID_FILE="$DATA_ROOT/gateway.pid"
LOCK_FILE="$DATA_ROOT/service.lock"

# Wait for Android boot completion
until [ "$(getprop sys.boot_completed)" = "1" ]; do
  sleep 2
done
sleep 3

mkdir -p "$DATA_ROOT/data" "$DATA_ROOT/logs" "$DATA_ROOT/tmp"

# Prevent duplicate watchdog instances
if [ -f "$LOCK_FILE" ]; then
  OLD_WATCHDOG=$(cat "$LOCK_FILE" 2>/dev/null)
  if [ -n "$OLD_WATCHDOG" ] && kill -0 "$OLD_WATCHDOG" 2>/dev/null; then
    exit 0
  fi
fi
echo $$ > "$LOCK_FILE"

export HOME="$DATA_ROOT"
export TMPDIR="$DATA_ROOT/tmp"
export LD_LIBRARY_PATH="$BIN_DIR${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}"
export CLR_OPENSSL_VERSION_OVERRIDE=3
export DOTNET_EnableDiagnostics=0
export DOTNET_GCHeapHardLimit=0x10000000
export DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1
export COMPUTER_MCP_ANDROID_GUI=1
export PATH="/system/bin:/system/xbin:/vendor/bin:/data/adb/ksu/bin:/data/adb/magisk:$PATH"

load_env() {
  if [ -f "$ENV_FILE" ]; then
    while IFS='=' read -r k v; do
      case "$k" in
        ''|'#'*) continue ;;
      esac
      export "$k=$v"
    done < "$ENV_FILE"
  fi
}

rotate_log() {
  if [ -f "$LOG_FILE" ]; then
    SIZE=$(wc -c < "$LOG_FILE" 2>/dev/null || echo 0)
    if [ "$SIZE" -gt 5242880 ]; then
      mv -f "$LOG_FILE" "${LOG_FILE}.old"
    fi
  fi
}

# Watchdog loop (stops cleanly if $DATA_ROOT/disabled exists)
while true; do
  if [ -f "$DATA_ROOT/disabled" ]; then
    rm -f "$PID_FILE"
    sleep 5
    continue
  fi

  load_env
  rotate_log

  if [ ! -x "$BIN" ]; then
    echo "[$(date '+%Y-%m-%d %H:%M:%S')] ERROR: binary missing or not executable: $BIN" >> "$LOG_FILE"
    sleep 10
    continue
  fi

  echo "[$(date '+%Y-%m-%d %H:%M:%S')] INFO: Starting ComputerMcp --gateway --config $CFG" >> "$LOG_FILE"
  "$BIN" --gateway --config "$CFG" >> "$LOG_FILE" 2>&1 &
  CHILD_PID=$!
  echo "$CHILD_PID" > "$PID_FILE"
  wait "$CHILD_PID"
  EC=$?
  rm -f "$PID_FILE"
  echo "[$(date '+%Y-%m-%d %H:%M:%S')] WARN: ComputerMcp exited (code=$EC), restarting in 4s..." >> "$LOG_FILE"
  sleep 4
done
