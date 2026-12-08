import {build} from 'esbuild';
import {readFileSync,writeFileSync} from 'node:fs';
import {fileURLToPath} from 'node:url';
await build({entryPoints:[fileURLToPath(new URL('./main.js',import.meta.url))],bundle:true,minify:true,format:'esm',outfile:fileURLToPath(new URL('./bundle.js',import.meta.url))});
const html=readFileSync(new URL('./template.html',import.meta.url),'utf8').replace('__BUNDLE__',()=>readFileSync(new URL('./bundle.js',import.meta.url),'utf8').replaceAll('</script','<\\/script'));
writeFileSync(new URL('./control.html',import.meta.url),html);
