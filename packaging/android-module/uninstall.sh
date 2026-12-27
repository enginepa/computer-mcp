#!/system/bin/sh
# Stop running ComputerMcp watchdog and gateway process on module uninstall.
# User data under /data/adb/computer-mcp is preserved intentionally.

DATA_ROOT="/data/adb/computer-mcp"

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

if [ -f "$DATA_ROOT/service.lock" ]; then
  W_PID=$(cat "$DATA_ROOT/service.lock" 2>/dev/null)
  if is_proc_match "$W_PID" "computer_mcp/service.sh"; then
    kill "$W_PID" 2>/dev/null || true
  fi
  rm -f "$DATA_ROOT/service.lock"
fi

if [ -f "$DATA_ROOT/gateway.pid" ]; then
  G_PID=$(cat "$DATA_ROOT/gateway.pid" 2>/dev/null)
  if is_proc_match "$G_PID" "ComputerMcp"; then
    kill "$G_PID" 2>/dev/null || true
  fi
  rm -f "$DATA_ROOT/gateway.pid"
fi
