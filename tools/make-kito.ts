/**
 * Regenerates Kito from BadCharacters (github.com/badsadcode/BadCharacters, never modified here).
 *
 *   cd <BadCharacters checkout>
 *   npx tsx <Riverborn>/tools/make-kito.ts <Riverborn>/Assets/Characters/Kito
 *
 * Writes Kito.glb (all clips) and Kito.badchar.json (the recipe, also usable in the BadCharacters app).
 * Kito (Tom's design): a boy from Bosambe, orange shirt, red shorts, a mop of dark curls, a big grin.
 */
import { mkdirSync, writeFileSync } from 'node:fs';
import { join, resolve } from 'node:path';
import { pathToFileURL } from 'node:url';

async function main() {
const bc = (p: string) => pathToFileURL(resolve(process.cwd(), p)).href;
const { randomRecipe } = await import(bc('src/core/recipe.ts'));
const { generateCharacter } = await import(bc('src/core/character.ts'));
const { exportGlb } = await import(bc('src/export/gltf.ts'));

const out = process.argv[2] ?? 'out/Kito';
const rc = randomRecipe(1900, 'chibi', 'casual');
rc.name = 'Kito';
Object.assign(rc.body, { race: 'human', gender: 0.05, muscle: 0.35, fat: 0.1, skin: '#5a3825' });
Object.assign(rc.face, { eyes: 'round', iris: '#2a1a10', mouth: 'grin', brows: 'thin', browColor: '#140d08', blush: false, nose: true });
const none = (c = '#222222') => ({ id: 'none', color: c, color2: c });
for (const slot of Object.keys(rc.outfit)) rc.outfit[slot] = none();
rc.outfit.hair = { id: 'messy', color: '#140d08', color2: '#140d08' }; // the mop of dark curls
rc.outfit.top = { id: 'tee', color: '#e8731c', color2: '#e8731c' }; // orange shirt
rc.outfit.bottom = { id: 'shorts', color: '#c0281e', color2: '#c0281e' }; // red shorts
rc.mesh.detail = 'medium';

const ch = generateCharacter(rc);
const glb = exportGlb(ch);
mkdirSync(out, { recursive: true });
writeFileSync(join(out, 'Kito.glb'), glb);
writeFileSync(join(out, 'Kito.badchar.json'), JSON.stringify(rc, null, 2));
console.log(`Kito.glb ${(glb.length / 1024).toFixed(0)} KB, ${ch.stats.triangles} tris, ${ch.clips?.length ?? '?'} clips`);
}

main();
