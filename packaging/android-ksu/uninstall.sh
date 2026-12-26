#!/system/bin/sh
# Stop running ComputerMcp watchdog and gateway process on module uninstall.
# User data under /data/adb/computer-mcp is preserved intentionally.

DATA_ROOT="/data/adb/computer-mcp"

if [ -f "$DATA_ROOT/service.lock" ]; then
  W_PID=$(cat "$DATA_ROOT/service.lock" 2>/dev/null)
  [ -n "$W_PID" ] && kill "$W_PID" 2>/dev/null || true
  rm -f "$DATA_ROOT/service.lock"
fi

if [ -f "$DATA_ROOT/gateway.pid" ]; then
  G_PID=$(cat "$DATA_ROOT/gateway.pid" 2>/dev/null)
  [ -n "$G_PID" ] && kill "$G_PID" 2>/dev/null || true
  rm -f "$DATA_ROOT/gateway.pid"
fi
