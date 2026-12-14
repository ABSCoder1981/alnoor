import { describe, expect, it } from 'vitest'
import { signInMessage, whatsAppLink } from './whatsapp'

describe('WhatsApp sign-in message', () => {
  it('has the sign-in details and the app link', () => {
    const message = signInMessage('Aisha', '+919800000001', 'noor-1234', 'https://example.test/api/app/download')
    expect(message).toContain('Phone: +919800000001')
    expect(message).toContain('Password: noor-1234')
    expect(message).toContain('https://example.test/api/app/download')
  })

  it('links to the number with digits only and an encoded message', () => {
    const link = whatsAppLink('+91 98000-00001', 'a & b\nc')
    expect(link).toBe('https://wa.me/919800000001?text=a%20%26%20b%0Ac')
  })
})
