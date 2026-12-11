#!/bin/sh
set -eu
install -d -m 0700 -o app -g app "$Campus__DataDirectory"
cd /app
exec setpriv --reuid=app --regid=app --init-groups dotnet Cems.dll
