#!/usr/bin/env bash
# The Mac desktop app, built and tried on the Mac (from Windows Git Bash or any shell with ssh). See tools/mac-ios.sh
# for the host and the iOS app.
#
#   tools/mac-app.sh run                          build and start it with a test data folder (~/rc-mac/data)
#   tools/mac-app.sh stop                         quit the copy `run` started
#   tools/mac-app.sh log                          print its newest log file
#   tools/mac-app.sh shot <out.png> [n]           screenshot the app's window (n: which, front first; default 1).
#                                                 Needs Screen Recording for /usr/libexec/sshd-keygen-wrapper on the Mac
#   tools/mac-app.sh pack [version]               build the release (tools/mac-pack.sh) and copy it to artifacts/mac
#   tools/mac-app.sh developer-id-csr             a Developer ID certificate request, copied to artifacts/mac (upload it
#                                                 at developer.apple.com → Certificates → + → Developer ID Application,
#                                                 G2 Sub-CA; only the account holder can)
#   tools/mac-app.sh developer-id-install <.cer>  install the downloaded certificate in the signing keychain
set -euo pipefail

HOST="${MAC_HOST:-mac-studio}"
DIR="${MAC_DIR:-src/roster-control}"
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
TEST=rc-mac # test run's home on the Mac: ~/rc-mac/{publish,data,pid}

remote() {
    ssh -o BatchMode=yes "$HOST" "export DOTNET_ROOT=\$HOME/.dotnet PATH=\$HOME/.dotnet:\$PATH DOTNET_CLI_TELEMETRY_OPTOUT=1 MSBUILDDISABLENODEREUSE=1; [ -f ~/.appstoreconnect/rostercontrol.env ] && . ~/.appstoreconnect/rostercontrol.env; cd \"$DIR\" && $*"
}

sync() { MAC_HOST="$HOST" MAC_DIR="$DIR" bash "$ROOT/tools/mac-ios.sh" sync; }

stop() {
    # Only the copy this script started (its process id is in ~/rc-mac/pid).
    ssh -o BatchMode=yes "$HOST" "p=\$(cat ~/$TEST/pid 2>/dev/null) && kill \$p 2>/dev/null; sleep 2; kill -0 \$p 2>/dev/null && kill -9 \$p; rm -f ~/$TEST/pid; true"
}

run() {
    sync
    stop
    remote "rm -rf ~/$TEST/publish && dotnet publish src/RosterControl.Desktop -c Release -r osx-arm64 --self-contained -nologo -v quiet -o ~/$TEST/publish"
    ssh -o BatchMode=yes "$HOST" "mkdir -p ~/$TEST/data && cd ~/$TEST/publish && (nohup ./RosterControl --data ~/$TEST/data >~/$TEST/run.log 2>&1 & echo \$! > ~/$TEST/pid)"
    echo "Started on $HOST (data in ~/$TEST/data)"
}

log() { ssh -o BatchMode=yes "$HOST" "cat \"\$(ls -t ~/$TEST/data/logs/*.log | head -1)\""; }

shot() {
    local out="${1:?output file}" n="${2:-1}" id
    id="$(ssh -o BatchMode=yes "$HOST" "cd \"$DIR\" && swift tools/mac/window-ids.swift 2>/dev/null" | sed -n "${n}p" | cut -d' ' -f1)"
    [ -n "$id" ] || { echo "No Roster Control window on $HOST"; exit 1; }
    ssh -o BatchMode=yes "$HOST" "screencapture -x -o -l $id /tmp/rc-window.png && cat /tmp/rc-window.png" > "$out"
    echo "Saved $out"
}

pack() {
    sync
    remote "bash tools/mac-pack.sh ${1:-}"
    mkdir -p "$ROOT/artifacts/mac"
    ssh -o BatchMode=yes "$HOST" "cd \"$DIR/artifacts/mac/Releases\" && tar -cf - ." | tar -xf - -C "$ROOT/artifacts/mac"
    echo "Copied to artifacts/mac"
}

developer_id_csr() {
    sync
    remote "dotnet run tools/AppleSigning.cs -- --developer-id-csr ~/$TEST/DeveloperID.certSigningRequest"
    mkdir -p "$ROOT/artifacts/mac"
    ssh -o BatchMode=yes "$HOST" "cat ~/$TEST/DeveloperID.certSigningRequest" > "$ROOT/artifacts/mac/DeveloperID.certSigningRequest"
    echo "Saved artifacts/mac/DeveloperID.certSigningRequest"
}

developer_id_install() {
    local cer="${1:?the downloaded .cer file}"
    sync
    ssh -o BatchMode=yes "$HOST" "mkdir -p ~/$TEST && cat > ~/$TEST/developer_id.cer" < "$cer"
    remote "dotnet run tools/AppleSigning.cs -- --developer-id-install ~/$TEST/developer_id.cer"
}

case "${1:-}" in
    run) run ;;
    stop) stop ;;
    log) log ;;
    shot) shot "${2:-}" "${3:-1}" ;;
    pack) pack "${2:-}" ;;
    developer-id-csr) developer_id_csr ;;
    developer-id-install) developer_id_install "${2:-}" ;;
    *) sed -n '2,18p' "$0"; exit 1 ;;
esac
