import { describe, expect, it } from 'vitest'
import { checkProductionApiUrl, contentSecurityPolicy, DEFAULT_LIVEKIT_ORIGINS, headersFile } from './securityHeaders.ts'

describe('security headers for the static host', () => {
  it('allows only this site, the API origin and LiveKit to be contacted', () => {
    const csp = contentSecurityPolicy('https://api.example.com/some/path', DEFAULT_LIVEKIT_ORIGINS)

    expect(csp).toContain("connect-src 'self' https://api.example.com wss://*.livekit.cloud https://*.livekit.cloud;")
    expect(csp).toContain("script-src 'self';")
    expect(csp).not.toContain('unsafe-inline')
    expect(csp).not.toContain('unsafe-eval')
    expect(csp).toContain("frame-ancestors 'none'")
  })

  it('writes a Cloudflare Pages _headers file for every page and caches hashed assets', () => {
    const file = headersFile('https://api.example.com', DEFAULT_LIVEKIT_ORIGINS)

    expect(file.startsWith('/*\n  Content-Security-Policy: ')).toBe(true)
    expect(file).toContain('  Strict-Transport-Security: max-age=31536000\n')
    expect(file).toContain('  Permissions-Policy: camera=(self), microphone=(self)')
    expect(file).toContain('/assets/*\n  Cache-Control: public, max-age=31536000, immutable\n')
  })

  it('refuses a production build without an HTTPS API address', () => {
    expect(() => checkProductionApiUrl(undefined)).toThrow(/VITE_API_BASE_URL/)
    expect(() => checkProductionApiUrl('http://1.2.3.4:5080')).toThrow(/https/)
    expect(checkProductionApiUrl('https://203.0.113.10')).toBe('https://203.0.113.10')
    expect(checkProductionApiUrl('http://localhost:5080')).toBe('http://localhost:5080')
  })
})
