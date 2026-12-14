#!/bin/bash
#
# Pull this repository and its libraries, and build everything. No Node.js
# needed: the client has no web frontend, and the Mimir servers of the tests
# are built without theirs.

set -e

cd "$(dirname "$0")"

git pull
git submodule update --init --recursive
dotnet build MimirSyncClientCLI.slnx
