#!/bin/sh
# Decompile a PS-X EXE with Ghidra headless (no window).
#   sh tools/ps1/ghidra_psx.sh <game> <path-to-psx-exe> <name>
# Strips the 0x800 header, imports the text image as raw MIPS R3000 LE at t_addr, analyses, and
# writes one .c per function to work/<game>/ghidra/decomp/<name>/ (PsxDecompileAll.java).
set -e
ROOT="$(cd "$(dirname "$0")/../.." && pwd -W 2>/dev/null || pwd)"
GAME=$1; EXE=$2; NAME=$3
OUT="$ROOT/work/$GAME/ghidra"
mkdir -p "$OUT/proj" "$OUT/decomp/$NAME"
read PC TADDR GP CEND <<X
$(python -I -c "
import struct,sys
d=open(sys.argv[1],'rb').read()
pc,gp,ta,ts=struct.unpack_from('<4I',d,0x10)
open(sys.argv[2],'wb').write(d[0x800:0x800+ts])
w=struct.unpack_from('<64I',d,0x800+pc-ta)
hi=[x&0xffff for x in w if x>>16==0x3c1c][0]; lo=[x&0xffff for x in w if x>>16==0x279c][0]
ws=struct.unpack_from('<%dI'%(ts//4),d,0x800); run=0; cend=0
for i,v in enumerate(ws):
    run = run+1 if (ta<=v<ta+ts and v%4==0) else 0
    if run==40: cend=ta+(i-39)*4; break
print('%x %x %x %x'%(pc,ta,(hi<<16)+lo-(0x10000 if lo&0x8000 else 0),cend))" "$EXE" "$OUT/$NAME.text.bin")
X
export JAVA_HOME="$(ls -d "/c/Program Files/Java/jdk-"* | sort | tail -1)"
GH="$(ls -d "$ROOT"/tools-ext/ghidra_*_PUBLIC | head -1)"
"$GH/support/analyzeHeadless.bat" "$OUT/proj" "$NAME" -import "$OUT/$NAME.text.bin" -overwrite \
  -loader BinaryLoader -loader-baseAddr 0x$TADDR -processor "MIPS:LE:32:default" -cspec default \
  -scriptPath "$ROOT/tools/ps1" -preScript PsxEntry.java $PC $GP $CEND \
  -postScript PsxDecompileAll.java "$OUT/decomp/$NAME" < /dev/null > "$OUT/$NAME.log" 2>&1
tail -3 "$OUT/$NAME.log"
