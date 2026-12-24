// Checks that one place decides Playwright's version: Coral.Web's package.json. The agent image
// (.kiruna/Dockerfile.agent) installs the same @playwright/test and @playwright/cli versions and the browsers they use.
// Usage: bun .kiruna/check-playwright.ts. Exits 1 when a check fails.
// With Coral.Web's node_modules installed it also checks that the test runner and the CLI use the same Chromium
// and Firefox builds, so one browser folder serves both (the CLI pins its own playwright-core).
import { existsSync, readFileSync } from 'node:fs'
import { dirname, join } from 'node:path'

const root = join(import.meta.dir, '..')
const web = join(root, 'src/clients/Coral.Web')

let failed = false
const check = (name: string, ok: boolean, detail: string) => {
  console.info(`${ok ? 'ok  ' : 'FAIL'} ${name}: ${detail}`)
  if (!ok) failed = true
}

const pkg = JSON.parse(readFileSync(join(web, 'package.json'), 'utf8')) as { devDependencies: Record<string, string> }
const docker = readFileSync(join(root, '.kiruna/Dockerfile.agent'), 'utf8')
const arg = (name: string) => docker.match(new RegExp(`^ARG ${name}=(\\S+)`, 'm'))?.[1]

for (const [name, argName] of [['@playwright/test', 'PLAYWRIGHT_VERSION'], ['@playwright/cli', 'PLAYWRIGHT_CLI_VERSION']]) {
  const version = pkg.devDependencies[name]
  check(`${name} exact`, !!version && /^\d+\.\d+\.\d+$/.test(version), `package.json has ${version ?? 'none'}`)
  const image = arg(argName)
  check(`${argName}`, image === version, `Dockerfile.agent has ${image ?? 'none'}, package.json ${version ?? 'none'}`)
}

// The names `playwright install` takes, and the ones in playwright-core's browsers.json.
const browsers = [['chromium', 'chromium-headless-shell'], ['firefox', 'firefox']] as const
const installed = docker.match(/playwright\/cli\.js install ([^\\\n]+)/)?.[1].trim().split(/\s+/).filter((a) => !a.startsWith('--')) ?? []
for (const [name] of browsers) {
  check(`${name} in the image`, installed.includes(name), `Dockerfile.agent installs ${installed.join(' and ') || 'none'}`)
}

/** The playwright-core that `from` (a package folder) resolves, and the revision of each browser it uses. */
function core(from: string) {
  const dir = dirname(Bun.resolveSync('playwright-core/package.json', from))
  const all = JSON.parse(readFileSync(join(dir, 'browsers.json'), 'utf8')) as { browsers: { name: string; revision: string }[] }
  const version = (JSON.parse(readFileSync(join(dir, 'package.json'), 'utf8')) as { version: string }).version
  return { version, revision: (name: string) => all.browsers.find((b) => b.name === name)?.revision }
}

if (existsSync(join(web, 'node_modules/@playwright/test'))) {
  const runner = dirname(Bun.resolveSync('playwright/package.json', join(web, 'node_modules/@playwright/test')))
  const test = core(runner)
  const cli = core(join(web, 'node_modules/@playwright/cli'))
  for (const [name, build] of browsers) {
    const [a, b] = [test.revision(build), cli.revision(build)]
    check(`one ${name} build`, !!a && a === b, `${build} ${a} (playwright-core ${test.version}, test runner) and ${b} (${cli.version}, CLI)`)
  }
} else {
  console.info('skip one build of each browser: run bun install in src/clients/Coral.Web first')
}

process.exit(failed ? 1 : 0)
