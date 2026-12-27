#!/bin/bash
set -eu
mkdir -p renders
c++ -O3 -std=c++17 -pthread src/render.cpp -o render
for m in M1 M2 M3 F1 F2 F3 BaseM1 BaseM2 BaseM3 BaseF1 BaseF2 BaseF3; do
 (cd output/$m && ../../render ../../renders/$m 384 864 4 25 4 104 3 227 0)
done
node src/png.mjs renders/street 384 864 renders/{M1,M2,M3,F1,F2,F3}
node src/png.mjs renders/bases 384 864 renders/{BaseM1,BaseM2,BaseM3,BaseF1,BaseF2,BaseF3}
for m in M2 Chest Run; do
 (cd output/$m && ../../render ../../renders/test$m 410 920 4 42 5 102 3 221 0)
 (cd output/$m && ../../render ../../renders/org$m 410 920 4 16 5 102 3 221 1)
done
node src/png.mjs renders/effects 410 920 renders/{testM2,orgM2,testChest,orgChest,testRun,orgRun}
(cd output/M2
 ../../render ../../renders/front 500 968 4 3 4 96 4 207 0
 ../../render ../../renders/profile 500 968 4 88 4 96 4 207 0
 ../../render ../../renders/quarter 500 968 4 52 6 96 4 207 0
 ../../render ../../renders/organs 500 968 4 42 4 96 4 207 1)
node src/png.mjs renders/vasily 500 968 renders/{front,quarter,profile,organs}
