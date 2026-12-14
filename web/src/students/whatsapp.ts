/**
 * "Send on WhatsApp" for a new or reset sign-in (owner request 2026-12-14). Opens WhatsApp to the student's number
 * with the message filled in; the teacher presses Send there. Nothing is sent by ALNoor itself.
 */
export function signInMessage(name: string, phone: string, password: string, appUrl: string): string {
  return [
    `Assalamu alaikum ${name},`,
    'here is your sign-in for the ALNoor Quran class.',
    `Phone: ${phone}`,
    `Password: ${password}`,
    `App: ${appUrl}`,
    'You can change the password in the app.',
  ].join('\n')
}

export function whatsAppLink(phone: string, message: string): string {
  return `https://wa.me/${phone.replace(/\D/g, '')}?text=${encodeURIComponent(message)}`
}
