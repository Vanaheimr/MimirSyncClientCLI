#!/bin/bash
#
# Start the sync client with whatever was passed here, e.g.
#
#   ./run.sh --status
#
# --help lists the switches. Build first (./updateAndBuild.sh): --no-build is
# safe, because --version and the banner print the commit every assembly was
# built from, so a stale binary says so itself.

set -e
cd "$(dirname "$0")"

dotnet run --no-build --no-restore --project MimirSyncClientCLI -- "$@"
