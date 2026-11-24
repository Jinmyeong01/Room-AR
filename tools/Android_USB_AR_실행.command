#!/bin/zsh
set -eu
exec python3 "${0:A:h}/phone_demo.py" --usb "$@"
