import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'
import { execFileSync } from 'node:child_process'
import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'

const projectDirectory = fileURLToPath(new URL('.', import.meta.url))
const packageManifest = JSON.parse(readFileSync(new URL('./package.json', import.meta.url), 'utf8')) as {
  version?: unknown
}
const packageVersion = typeof packageManifest.version === 'string' && packageManifest.version.trim()
  ? packageManifest.version.trim()
  : 'unknown'

function getGitRevision(): string | null {
  try {
    const revision = execFileSync('git', ['rev-parse', '--short=8', 'HEAD'], {
      cwd: projectDirectory,
      stdio: ['ignore', 'pipe', 'ignore'],
    }).toString().trim()

    return revision || null
  } catch {
    return null
  }
}

function getBuildTimestampUtc(): string {
  const configuredTimestamp = process.env.FILE_SYNC_BUILD_TIMESTAMP_UTC?.trim()

  if (!configuredTimestamp) {
    return new Date().toISOString()
  }

  const parsedTimestamp = new Date(configuredTimestamp)

  if (Number.isNaN(parsedTimestamp.getTime())) {
    throw new Error('FILE_SYNC_BUILD_TIMESTAMP_UTC must be a valid UTC timestamp.')
  }

  return parsedTimestamp.toISOString()
}

function formatBuildTimestampUtc(timestamp: string): string {
  return `${timestamp.slice(0, 19).replace('T', ' ')} UTC`
}

const gitRevision = getGitRevision()
const configuredBuildId = process.env.FILE_SYNC_BUILD_ID?.trim() || process.env.FILE_SYNC_BUILD_VERSION?.trim()
const buildId = configuredBuildId || (gitRevision ? `${packageVersion}+${gitRevision}` : packageVersion)
const buildTimestampUtc = formatBuildTimestampUtc(getBuildTimestampUtc())

// https://vite.dev/config/
export default defineConfig({
  plugins: [react()],
  define: {
    __FILE_SYNC_BUILD_ID__: JSON.stringify(buildId),
    __FILE_SYNC_BUILD_TIMESTAMP_UTC__: JSON.stringify(buildTimestampUtc),
  },
  server: {
    proxy: {
      '/api': 'http://localhost:5000',
    },
  },
})
