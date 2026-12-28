#!/usr/bin/env bash
# Opens a window on the real desktop that shows the invisible session of run-headless.sh, also over restarts. Close it to stop.
HERE=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd); . "$HERE/env.sh"
exec /usr/bin/python3 -I "$HERE/watch.py" "$VIEW"
