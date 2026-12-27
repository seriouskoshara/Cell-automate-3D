import fs from 'node:fs';
import assert from 'node:assert/strict';
import { pathToFileURL } from 'node:url';

const json = name => JSON.parse(fs.readFileSync((process.env.MODEL??'output/M2')+'/'+name, 'utf8'));
const model = json('blocks.json');
const {organs, bounds} = json('anatomy.json');

// Coordinate intervals are half-open in 1/16 units. Preserve part, material and region.
export function split(blocks, axis, plane) {
  if (![0,1,2].includes(axis) || !Number.isInteger(plane)) throw Error('Нужны ось 0, 1 или 2 и целая координата');
  const sides = [[], []];
  function visit(block) {
    const [x,y,z,size,mat,part,zone] = block;
    if (block[axis] >= plane) { sides[1].push(block); return; }
    if (block[axis] + size <= plane) { sides[0].push(block); return; }
    const half = size / 2;
    assert(Number.isInteger(half));
    for (const i of [0,half]) for (const j of [0,half]) for (const k of [0,half])
      visit([x+i,y+j,z+k,half,mat,part,zone]);
  }
  for (const b of blocks) visit(b);
  return sides;
}

function volumes(blocks) {
  const sums = organs.map(() => 0);
  for (const b of blocks) sums[b[6]] += b[3] ** 3;
  return sums;
}

// An example local growth starts at the elementary voxel nearest an organ's centroid.
// Once selected, store this point with the mutation. Do not select again after a cut.
export function anchor(blocks, id) {
  const index = organs.findIndex(o => o.id === id);
  if (index < 0) throw Error('Нет такой зоны');
  const target = organs[index].center.map(c => c*16);
  let min = Infinity, point;
  for (const b of blocks) if (b[6] === index) {
    const p = target.map((c,i) => Math.max(b[i],Math.min(b[i]+b[3]-1,Math.floor(c))));
    const distance = p.reduce((d,x,i) => d+(x+.5-target[i])**2,0);
    if (distance < min) { min = distance; point = p; }
  }
  if (!point) throw Error('Зоны нет в этом фрагменте');
  return point;
}

function run(axis, plane, zone, exportDir) {
  const a = 'xyz'.indexOf(axis);
  if (axis.length !== 1 || a < 0 || !Number.isInteger(plane) || plane < bounds[0][a] || plane > bounds[1][a])
    throw Error('Пример вызова — node split.mjs x 0 lung.left');
  const halves = split(model, a, plane);
  const [low,high] = halves.map(volumes);
  const labels = [['Слева','Справа'],['Снизу','Сверху'],['Сзади','Спереди']][a];
  console.table(organs.map(({id,volume},i) => {
    assert.equal(low[i]+high[i],volume);
    return {id,[labels[0]]:low[i],[labels[1]]:high[i],['% '+labels[0].toLowerCase()]:+(100*low[i]/volume).toFixed(2)};
  }));
  const point = anchor(model,zone);
  const owner = Number(point[a] >= plane);
  console.log('Очаг',zone,point,'→',labels[owner]);
  if (exportDir) {
    fs.mkdirSync(exportDir);
    for (let i=0;i<2;i++) fs.writeFileSync(exportDir+'/'+['low','high'][i]+'.json',
      JSON.stringify({blocks:halves[i],growth:i===owner?{zone,point}:null}));
  }
}
if (process.argv[1] && pathToFileURL(process.argv[1]).href === import.meta.url) {
  const [axis='x', plane='0', zone='lung.left', folder] = process.argv.slice(2);
  run(axis,Number(plane),zone,folder);
}
