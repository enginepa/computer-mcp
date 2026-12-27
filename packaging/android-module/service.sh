#!/system/bin/sh
# ComputerMcp KernelSU / Magisk / APatch late_start service script

MODDIR="${0%/*}"
DATA_ROOT="/data/adb/computer-mcp"
BIN_DIR="$MODDIR/bin"
BIN="$BIN_DIR/ComputerMcp"
CFG="$DATA_ROOT/gateway.json"
ENV_FILE="$DATA_ROOT/.env.local"
LOG_FILE="$DATA_ROOT/logs/gateway.log"
PID_FILE="$DATA_ROOT/gateway.pid"
LOCK_FILE="$DATA_ROOT/service.lock"
FLOCK_FILE="$DATA_ROOT/service.flock"
DISABLED_FLAG="$DATA_ROOT/disabled"

mkdir -p "$DATA_ROOT/data" "$DATA_ROOT/logs" "$DATA_ROOT/tmp"

# Find KernelSU / Magisk / APatch busybox for atomic flock
BUSYBOX=""
for _bb in /data/adb/ksu/bin/busybox /data/adb/magisk/busybox /data/adb/ap/bin/busybox; do
  if [ -x "$_bb" ]; then
    BUSYBOX="$_bb"
    break
  fi
done

is_proc_match() {
  _pid="$1"
  _pat="$2"
  [ -n "$_pid" ] || return 1
  [ -r "/proc/$_pid/cmdline" ] || return 1
  _cmd=$(tr '\0' ' ' < "/proc/$_pid/cmdline" 2>/dev/null) || return 1
  case "$_cmd" in
    *"$_pat"*) return 0 ;;
    *) return 1 ;;
  esac
}

# Acquire an atomic file lock across mksh and busybox sh to avoid stale PID reuse after reboot.
# Re-exec via `busybox flock -n <file> busybox sh "$0"` avoids mksh O_CLOEXEC issues on fd > 2.
if [ -n "$BUSYBOX" ] && [ -z "${_CMCP_FLOCKED:-}" ]; then
  if "$BUSYBOX" flock --help 2>&1 | grep -q 'flock'; then
    _CMCP_FLOCKED=1 exec "$BUSYBOX" flock -n "$FLOCK_FILE" "$BUSYBOX" sh "$0" "$@"
  fi
fi

# Fallback PID lock check (only matches actual service.sh process)
if [ -f "$LOCK_FILE" ]; then
  OLD_WATCHDOG=$(cat "$LOCK_FILE" 2>/dev/null)
  if [ "$OLD_WATCHDOG" != "$$" ] && is_proc_match "$OLD_WATCHDOG" "computer_mcp/service.sh"; then
    exit 0
  fi
fi
echo $$ > "$LOCK_FILE"

# Wait for Android boot completion (skip delay if already booted, e.g. manual restart)
if [ "$(getprop sys.boot_completed)" != "1" ]; then
  until [ "$(getprop sys.boot_completed)" = "1" ]; do
    sleep 2
  done
  sleep 3
fi

export HOME="$DATA_ROOT"
export TMPDIR="$DATA_ROOT/tmp"
export LD_LIBRARY_PATH="$BIN_DIR${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}"
export CLR_OPENSSL_VERSION_OVERRIDE=3
export DOTNET_EnableDiagnostics=0
export DOTNET_GCHeapHardLimit=0x10000000
export DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1
export COMPUTER_MCP_ANDROID_GUI=1
export PATH="/system/bin:/system/xbin:/vendor/bin:/data/adb/ksu/bin:/data/adb/magisk:$PATH"

CHILD_PID=""
STOPPING=0
CR=$(printf '\r')

cleanup() {
  STOPPING=1
  if [ -n "$CHILD_PID" ] && kill -0 "$CHILD_PID" 2>/dev/null; then
    kill "$CHILD_PID" 2>/dev/null || true
    wait "$CHILD_PID" 2>/dev/null || true
  fi
  rm -f "$PID_FILE"
  if [ "$(cat "$LOCK_FILE" 2>/dev/null)" = "$$" ]; then
    rm -f "$LOCK_FILE"
  fi
  exit 0
}
trap '' HUP
trap cleanup TERM INT

load_env() {
  if [ -f "$ENV_FILE" ]; then
    while IFS='=' read -r k v || [ -n "$k" ]; do
      k="${k%"$CR"}"
      v="${v%"$CR"}"
      case "$k" in
        ''|'#'*) continue ;;
      esac
      k=$(printf '%s' "$k" | sed 's/^[[:space:]]*//;s/[[:space:]]*$//')
      case "$k" in
        [A-Za-z_][A-Za-z0-9_]*)
          export "$k=$v"
          ;;
      esac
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
while [ "$STOPPING" -eq 0 ]; do
  if [ -f "$DISABLED_FLAG" ]; then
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
  CHILD_PID=""
  rm -f "$PID_FILE"
  if [ "$STOPPING" -ne 0 ]; then
    break
  fi
  echo "[$(date '+%Y-%m-%d %H:%M:%S')] WARN: ComputerMcp exited (code=$EC), restarting in 4s..." >> "$LOG_FILE"
  sleep 4
done
