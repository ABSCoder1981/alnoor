// HTTP security headers for the teacher web app (PRD section 21.1). Used for the static host (Cloudflare Pages reads
// dist/_headers) and for `vite preview`, so the policy can be tried locally before it is deployed.

/** LiveKit Cloud signalling (wss) and region lookup (https); projects can be served from regional sub-hosts. */
export const DEFAULT_LIVEKIT_ORIGINS = ['wss://*.livekit.cloud', 'https://*.livekit.cloud']

export function contentSecurityPolicy(apiBaseUrl: string, liveKitOrigins: string[]): string {
  const api = new URL(apiBaseUrl).origin
  return [
    "default-src 'self'",
    "script-src 'self'",
    "style-src 'self'",
    "img-src 'self' data: blob:",
    "media-src 'self' blob:",
    "font-src 'self' data:",
    `connect-src 'self' ${[api, ...liveKitOrigins].join(' ')}`,
    "worker-src 'self' blob:",
    "object-src 'none'",
    "base-uri 'none'",
    "form-action 'self'",
    "frame-ancestors 'none'",
  ].join('; ')
}

export function securityHeaders(apiBaseUrl: string, liveKitOrigins: string[]): Record<string, string> {
  return {
    'Content-Security-Policy': contentSecurityPolicy(apiBaseUrl, liveKitOrigins),
    'X-Content-Type-Options': 'nosniff',
    'X-Frame-Options': 'DENY',
    'Referrer-Policy': 'no-referrer',
    // The classroom needs the camera and microphone of this site only.
    'Permissions-Policy': 'camera=(self), microphone=(self), geolocation=(), payment=(), usb=()',
  }
}

/** Cloudflare Pages `_headers` file. */
export function headersFile(apiBaseUrl: string, liveKitOrigins: string[]): string {
  const lines = ['/*']
  for (const [name, value] of Object.entries(securityHeaders(apiBaseUrl, liveKitOrigins))) {
    lines.push(`  ${name}: ${value}`)
  }
  lines.push('  Strict-Transport-Security: max-age=31536000')
  // Built files have content hashes in their names, so they never change: cache them for a year.
  lines.push('/assets/*', '  Cache-Control: public, max-age=31536000, immutable')
  return lines.join('\n') + '\n'
}

/** A production build must talk to the API over HTTPS (the release Android app and browsers require it). */
export function checkProductionApiUrl(apiBaseUrl: string | undefined): string {
  if (!apiBaseUrl) {
    throw new Error('Set VITE_API_BASE_URL (e.g. https://api.example.com) for the production build.')
  }
  const url = new URL(apiBaseUrl)
  const local = url.hostname === 'localhost' || url.hostname === '127.0.0.1'
  if (url.protocol !== 'https:' && !local) {
    throw new Error(`VITE_API_BASE_URL must use https:// in a production build (got ${apiBaseUrl}).`)
  }
  return apiBaseUrl
}
