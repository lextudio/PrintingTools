#!/usr/bin/env bash
# Gives an Ubuntu CI runner, or a Mac kept for testing, a CUPS queue whose printer is ippeveprinter, which keeps every job it receives as a file.
# Changes the machine's CUPS configuration, so do not run it on a computer you use.
# Usage: setup-cups-printer.sh <queue> <work-directory>
set -euo pipefail
queue=$1
work=$2
port=8631
mkdir -p "$work/spool"

if [[ "$(uname)" == Linux ]]; then
  sudo apt-get update -q
  sudo apt-get install -y -q cups cups-client cups-filters cups-ipp-utils avahi-daemon fonts-dejavu-core poppler-utils
  sudo systemctl start avahi-daemon cups
fi
sudo cupsctl --debug-logging

# PDF is the only format, so what arrives can be checked without a rasteriser.
nohup ippeveprinter -v -k -d "$work/spool" -p "$port" -n localhost -r off -f application/pdf "$queue" \
  > "$work/printer.log" 2>&1 < /dev/null &

uri="ipp://localhost:$port/ipp/print"
for _ in $(seq 30); do
  if ipptool -q "$uri" get-printer-attributes.test; then
    ready=1
    break
  fi
  sleep 1
done
if [[ -z "${ready:-}" ]]; then
  echo "The virtual printer did not start:"
  cat "$work/printer.log"
  exit 1
fi

# cupsctl restarts the server, which may not accept requests yet.
for attempt in $(seq 10); do
  if sudo lpadmin -p "$queue" -E -v "$uri" -m everywhere; then
    break
  fi
  if [[ "$attempt" == 10 ]]; then
    exit 1
  fi
  sleep 2
done
lpoptions -d "$queue"
lpstat -t
