#!/system/bin/sh
# KernelSU / Magisk Manager Action button: start / restart & check ComputerMcp health

MODDIR="${0%/*}"
DATA_ROOT="/data/adb/computer-mcp"
CFG="$DATA_ROOT/gateway.json"
PID_FILE="$DATA_ROOT/gateway.pid"
LOCK_FILE="$DATA_ROOT/service.lock"
DISABLED_FLAG="$DATA_ROOT/disabled"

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

get_listen() {
  _listen=""
  if [ -f "$CFG" ]; then
    _listen=$(sed -n 's/.*"listen"[[:space:]]*:[[:space:]]*"\([^"]*\)".*/\1/p' "$CFG" | head -n1)
  fi
  [ -z "$_listen" ] && _listen="127.0.0.1:8090"
  printf '%s' "$_listen"
}

get_port() {
  _listen="$1"
  _port="${_listen##*:}"
  case "$_port" in
    ''|*[!0-9]*) _port="8090" ;;
  esac
  printf '%s' "$_port"
}

start_watchdog_if_needed() {
  _wpid=$(cat "$LOCK_FILE" 2>/dev/null)
  if ! is_proc_match "$_wpid" "computer_mcp/service.sh"; then
    echo "- Watchdog not running; launching service.sh..."
    if [ -x "$MODDIR/service.sh" ]; then
      if command -v setsid >/dev/null 2>&1; then
        setsid sh "$MODDIR/service.sh" </dev/null >/dev/null 2>&1 &
      else
        sh "$MODDIR/service.sh" </dev/null >/dev/null 2>&1 &
      fi
    fi
  fi
}

echo "=== ComputerMcp Gateway Action ==="

if [ -f "$DISABLED_FLAG" ]; then
  rm -f "$DISABLED_FLAG"
  echo "- Removed disabled flag."
fi

OLD_PID=$(cat "$PID_FILE" 2>/dev/null)
if is_proc_match "$OLD_PID" "ComputerMcp"; then
  echo "- Restarting ComputerMcp (PID $OLD_PID)..."
  kill "$OLD_PID" 2>/dev/null || true
  j=0
  while [ "$j" -lt 10 ] && kill -0 "$OLD_PID" 2>/dev/null; do
    sleep 0.5 2>/dev/null || sleep 1
    j=$((j + 1))
  done
else
  OLD_PID=""
  rm -f "$PID_FILE"
fi

start_watchdog_if_needed

# Wait up to 10s for a new gateway instance to come up (watchdog sleeps 4s before restart)
NEW_PID=""
i=0
while [ "$i" -lt 20 ]; do
  CAND=$(cat "$PID_FILE" 2>/dev/null)
  if [ -n "$CAND" ] && [ "$CAND" != "$OLD_PID" ] && is_proc_match "$CAND" "ComputerMcp"; then
    NEW_PID="$CAND"
    break
  fi
  sleep 0.5 2>/dev/null || sleep 1
  i=$((i + 1))
done

LISTEN=$(get_listen)
PORT=$(get_port "$LISTEN")
LOCAL_URL="http://127.0.0.1:$PORT"

if [ -n "$NEW_PID" ]; then
  echo "- Status : RUNNING (PID $NEW_PID)"
else
  echo "- Status : NOT RUNNING (check $DATA_ROOT/logs/gateway.log)"
fi

if command -v curl >/dev/null 2>&1 && [ -n "$NEW_PID" ]; then
  HEALTH=""
  h=0
  while [ "$h" -lt 8 ]; do
    HEALTH=$(curl -fsS --max-time 2 "$LOCAL_URL/health" 2>/dev/null || true)
    [ -n "$HEALTH" ] && break
    sleep 0.5 2>/dev/null || sleep 1
    h=$((h + 1))
  done
  [ -n "$HEALTH" ] && echo "- Health : $HEALTH"
fi
echo "- Listen : $LISTEN"
echo "- Web UI : $LOCAL_URL/ui"
