// Generates app/build/icon.ico (multi-resolution) and icon.png from app/build/icon.svg.
// Run via `npm run icon` (from app/). Source of truth for the app icon is the SVG.
import { Resvg } from '@resvg/resvg-js'
import pngToIco from 'png-to-ico'
import { readFileSync, writeFileSync } from 'node:fs'
import { dirname, join } from 'node:path'
import { fileURLToPath } from 'node:url'

const here = dirname(fileURLToPath(import.meta.url))
const buildDir = join(here, '..', 'app', 'build')
const svg = readFileSync(join(buildDir, 'icon.svg'))

const renderPng = (size) =>
  new Resvg(svg, { fitTo: { mode: 'width', value: size } }).render().asPng()

// Sizes Windows expects inside an .ico.
const pngs = [16, 24, 32, 48, 64, 128, 256].map(renderPng)
writeFileSync(join(buildDir, 'icon.ico'), await pngToIco(pngs))

// 512px master PNG (used for Linux/macOS targets and general use).
writeFileSync(join(buildDir, 'icon.png'), renderPng(512))

console.log('Wrote app/build/icon.ico and app/build/icon.png')
