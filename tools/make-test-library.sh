#!/bin/sh
# Builds scratch/test-library: generated clips covering every coverage verdict. Needs ffmpeg on PATH.
# Run from Git Bash: sh tools/make-test-library.sh
set -e
cd "$(dirname "$0")/.."
mkdir -p scratch
L=scratch/test-library
rm -rf "$L"; mkdir -p "$L"
SRT=scratch/sub.srt; ASS=scratch/sub.ass; FULL=scratch/full.ass
printf '1\n00:00:00,500 --> 00:00:01,500\nHello there.\n' > $SRT
printf '[Script Info]\nScriptType: v4.00+\n\n[V4+ Styles]\nFormat: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding\nStyle: Default,Arial,20,&H00FFFFFF,&H000000FF,&H00000000,&H00000000,0,0,0,0,100,100,0,0,1,2,0,2,10,10,10,1\n\n[Events]\nFormat: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text\nDialogue: 0,0:00:00.50,0:00:01.50,Default,,0,0,0,,Hello there.\n' > $ASS
# Full ASS for the anime episode Teletext converts: dialogue to keep, a positioned sign and a song to drop
printf '[Script Info]\nScriptType: v4.00+\n\n[V4+ Styles]\nFormat: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding\nStyle: Default,Arial,20,&H00FFFFFF,&H000000FF,&H00000000,&H00000000,0,0,0,0,100,100,0,0,1,2,0,2,10,10,10,1\nStyle: Signs,Arial,20,&H00FFFFFF,&H000000FF,&H00000000,&H00000000,0,0,0,0,100,100,0,0,1,2,0,8,10,10,10,1\n\n[Events]\nFormat: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text\nDialogue: 0,0:00:00.20,0:00:00.90,Default,,0,0,0,,{\i1}I think we should go back to the house now,{\i0} before it gets dark.\nDialogue: 0,0:00:01.00,0:00:01.80,Default,,0,0,0,,You know that this is not what I wanted,\Nbut it is what we have.\nDialogue: 0,0:00:00.20,0:00:01.80,Signs,,0,0,0,,{\pos(160,20)}TOKYO-3\nDialogue: 0,0:00:00.20,0:00:01.80,OP,,0,0,0,,{\k20}Zan{\k20}ko{\k20}ku\n' > $FULL
V="-f lavfi -i testsrc=size=320x180:rate=24:duration=2"
A="-f lavfi -i sine=frequency=440:duration=2"
q() { ffmpeg -v error -y "$@"; }
clip() { out="$1"; lang="$2"; shift 2; mkdir -p "$(dirname "$out")"; q $V $A "$@" -c:v libx264 -preset ultrafast -c:a aac -metadata:s:a:0 language=$lang -shortest "$out"; }

# TV: one of each verdict
S="$L/TV/Plain Show/Season 01"
clip "$S/Plain Show - S01E01.mkv" eng
clip "$S/Plain Show - S01E02.mkv" eng; cp $SRT "$S/Plain Show - S01E02.en.srt"
clip "$S/Plain Show - S01E03.mkv" eng -i $SRT -map 0 -map 1 -map 2 -c:s srt -metadata:s:s:0 language=eng
clip "$S/Plain Show - S01E04.mkv" eng -i $SRT -map 0 -map 1 -map 2 -c:s srt
cp $SRT "$S/Plain Show - S01E05.forced.srt"; clip "$S/Plain Show - S01E05.mkv" eng
S2="$L/TV/Plain Show/Season 02"
clip "$S2/Plain Show - S02E01.mkv" eng -i $SRT -map 0 -map 1 -map 2 -c:s srt -metadata:s:s:0 language=spa
clip "$S2/Plain Show - S02E02.mkv" eng; cp $SRT "$S2/Plain Show - S02E02.eng.sdh.srt"
C="$L/TV/Covered Show/Season 01"
clip "$C/Covered Show - S01E01.mkv" eng; cp $SRT "$C/Covered Show - S01E01.en.srt"

# Anime: Japanese audio, signs-only, full ASS, nothing
N="$L/Anime/Mecha Show/Season 01"
clip "$N/Mecha Show - S01E01.mkv" jpn -i $ASS -map 0 -map 1 -map 2 -c:s ass -metadata:s:s:0 language=eng -metadata:s:s:0 "title=Signs & Songs" -disposition:s:0 forced
clip "$N/Mecha Show - S01E02.mkv" jpn -i $FULL -map 0 -map 1 -map 2 -c:s ass -metadata:s:s:0 language=eng -metadata:s:s:0 "title=Full Subtitles"
clip "$N/Mecha Show - S01E03.mkv" jpn

# Films
clip "$L/Films/Small Film (2001)/Small Film (2001).mkv" eng
mkdir -p "$L/Films/Subbed Film (1999)"
q $V $A -f srt -i $SRT -map 0 -map 1 -map 2 -c:v libx264 -preset ultrafast -c:a aac -c:s mov_text -metadata:s:s:0 language=eng -shortest "$L/Films/Subbed Film (1999)/Subbed Film (1999).mp4"
mkdir -p "$L/Films/Big Film (2020)"
q -f lavfi -i testsrc=size=3840x2160:rate=24:duration=1 $A -c:v libx265 -preset ultrafast -x265-params log-level=error:colorprim=bt2020:transfer=smpte2084:colormatrix=bt2020nc -pix_fmt yuv420p10le -c:a aac -metadata:s:a:0 language=eng -shortest "$L/Films/Big Film (2020)/Big Film (2020) - 2160p.mkv"
clip "$L/Films/Big Film (2020)/Big Film (2020) - 1080p.mkv" eng
clip "$L/Films/Big Film (2020)/Big Film (2020)-trailer.mkv" eng
# Strays: English SRTs that sit near a video under a name Plex will not read
STRAY=scratch/stray.srt
printf '1\n00:00:00,200 --> 00:00:00,900\nI think we should go back to the house now.\n\n2\n00:00:01,000 --> 00:00:01,800\nYou know that this is not what I wanted for you, but it is what we have.\n' > $STRAY
cp $STRAY "$S/Plain.Show.S01E01.1080p.WEB.h264-NTb.srt"
cp $STRAY "$S/Plain Show - S01E04.Spanish.srt"
mkdir -p "$L/Films/Small Film (2001)/Subs"; cp $STRAY "$L/Films/Small Film (2001)/Subs/English.srt"
rm -f $SRT $ASS $FULL $STRAY
find "$L" -type f | sort
