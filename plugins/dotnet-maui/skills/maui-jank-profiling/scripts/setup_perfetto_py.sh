#!/usr/bin/env bash
# Create a throwaway venv with the Perfetto trace_processor Python API.
# usage: setup_perfetto_py.sh <dir>   -> then run <dir>/bin/python analyze_trace.py ...
set -euo pipefail
DIR=${1:?usage: setup_perfetto_py.sh <venv-dir>}
python3 -m venv "$DIR"
"$DIR/bin/pip" -q install --disable-pip-version-check perfetto pandas numpy
"$DIR/bin/python" -c "import perfetto, pandas; print('perfetto python ready:', '$DIR/bin/python')"
