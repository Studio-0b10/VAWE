#!/bin/bash
# run.sh <VAWE zip>   Opens and closes two worlds in one program, the way single player does. VSDIR = a server folder of the game.
set -e
here=$(cd "$(dirname "$0")" && pwd); zip=$(realpath "$1"); VSDIR=${VSDIR:-/opt/vs/server}; W=$(mktemp -d /tmp/twoworlds.XXXX)
dotnet build -v q -c Release -o "$W/build" "$here" -p:VSDIR="$VSDIR" 2>&1 | grep -E "error" && exit 1
cp -rs "$VSDIR" "$W/game"; cp "$W/build/twoworlds.dll" "$W/game/"; cp "$VSDIR/VintagestoryServer.runtimeconfig.json" "$W/game/twoworlds.runtimeconfig.json"
port=${PORT:-42970}
for w in one two; do
  mkdir -p "$W/$w/mods"; cp "$zip" "$W/$w/mods/"
  (cd "$VSDIR" && timeout 60 dotnet VintagestoryServer.dll --dataPath "$W/$w" --genconfig >/dev/null 2>&1) || true
  python3 - "$W/$w" $port $([ $w = one ] && echo 1024000 || echo 512000) <<'P'
import json,sys
d,port,size=sys.argv[1],int(sys.argv[2]),int(sys.argv[3]); f=d+"/serverconfig.json"; c=json.load(open(f))
c.update(Port=port,VerifyPlayerAuth=False,AdvertiseServer=False,ModPaths=["Mods",d+"/mods"],MapSizeX=size,MapSizeZ=size)
c["WorldConfig"].update(Seed="4242",WorldType="superflat",PlayStyle="creativebuilding",PlayStyleLangCode="creativebuilding",MapSizeY=256,SaveFileLocation=d+"/Saves/default.vcdbs"); c["WorldConfig"]["WorldConfiguration"]=dict(c["WorldConfig"].get("WorldConfiguration") or {},worldWidth=str(size),worldLength=str(size)); json.dump(c,open(f,"w"))
P
  port=$((port+1))
done
cd "$W/game"; code=0; timeout 600 dotnet twoworlds.dll "$W/one" "$W/two" < /dev/null > "$W/out.txt" 2>&1 || code=$?
grep -E "^(ok|FAIL|ALL|[0-9]+ FAILED)|^Unhandled|^   at |CRASH" "$W/out.txt" || tail -20 "$W/out.txt"
[ $code = 0 ] && rm -rf "$W" || echo "see $W"; exit $code
