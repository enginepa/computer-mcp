#!/system/bin/sh
# KernelSU / Magisk Manager Action button: restart & check ComputerMcp health

DATA_ROOT="/data/adb/computer-mcp"
PID_FILE="$DATA_ROOT/gateway.pid"
DISABLED_FLAG="$DATA_ROOT/disabled"

echo "=== ComputerMcp Gateway Action ==="

if [ -f "$DISABLED_FLAG" ]; then
  rm -f "$DISABLED_FLAG"
  echo "- Removed disabled flag; watchdog will start ComputerMcp."
elif [ -f "$PID_FILE" ]; then
  PID=$(cat "$PID_FILE" 2>/dev/null)
  if [ -n "$PID" ] && kill -0 "$PID" 2>/dev/null; then
    echo "- Restarting ComputerMcp (PID $PID)..."
    kill "$PID" 2>/dev/null
  fi
fi

sleep 5

if [ -f "$PID_FILE" ]; then
  NEW_PID=$(cat "$PID_FILE" 2>/dev/null)
  if [ -n "$NEW_PID" ] && kill -0 "$NEW_PID" 2>/dev/null; then
    echo "- Status : RUNNING (PID $NEW_PID)"
  else
    echo "- Status : STARTING / NOT RUNNING"
  fi
else
  echo "- Status : NOT RUNNING (check $DATA_ROOT/logs/gateway.log)"
fi

if command -v curl >/dev/null 2>&1; then
  HEALTH=$(curl -fsS --max-time 2 http://127.0.0.1:8090/health 2>/dev/null || true)
  [ -n "$HEALTH" ] && echo "- Health : $HEALTH"
fi
echo "- Web UI : http://127.0.0.1:8090/ui"
