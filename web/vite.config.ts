import react from '@vitejs/plugin-react'
import { defineConfig, loadEnv, type Plugin } from 'vite'
import { checkProductionApiUrl, DEFAULT_LIVEKIT_ORIGINS, headersFile, securityHeaders } from './securityHeaders.ts'

// https://vite.dev/config/
export default defineConfig(({ command, mode }) => {
  const env = loadEnv(mode, process.cwd(), '')
  const apiBaseUrl = env.VITE_API_BASE_URL || 'http://localhost:5080'
  // Space-separated; only for the security policy (not part of the app bundle). Local LiveKit: ws://<pc-ip>:7880
  const liveKitOrigins = env.CSP_LIVEKIT_ORIGINS ? env.CSP_LIVEKIT_ORIGINS.split(/\s+/).filter(Boolean) : DEFAULT_LIVEKIT_ORIGINS

  // `npm run build:release` (the deploy build) must have a real HTTPS API address; plain `npm run build` (CI) need not.
  if (command === 'build' && mode === 'release') {
    checkProductionApiUrl(env.VITE_API_BASE_URL)
  }

  // Writes dist/_headers for Cloudflare Pages.
  const staticHostHeaders: Plugin = {
    name: 'alnoor-static-host-headers',
    apply: 'build',
    generateBundle() {
      this.emitFile({ type: 'asset', fileName: '_headers', source: headersFile(apiBaseUrl, liveKitOrigins) })
    },
  }

  return {
    plugins: [react(), staticHostHeaders],
    // `npm run preview` serves the build with the same headers as production.
    preview: { headers: securityHeaders(apiBaseUrl, liveKitOrigins) },
  }
})
