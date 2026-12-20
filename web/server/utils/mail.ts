import nodemailer, { type Transporter } from 'nodemailer'
import { getRequestURL, type H3Event } from 'h3'

let transporter: Transporter | null = null

export type MailMessage = {
  to: string
  subject: string
  text: string
}

/**
 * Sends transactional mail through SMTP_URL when configured. Without SMTP the
 * message (including the one-time link) is written to the server console so
 * local installations can complete verification and password-reset flows.
 */
export async function sendMail(message: MailMessage): Promise<{ delivered: boolean; mode: 'smtp' | 'log' }> {
  const config = useRuntimeConfig()
  const smtpUrl = String(config.smtpUrl || '')
  if (!smtpUrl) {
    console.info(`[cadence mail:outbox]\nTo: ${message.to}\nSubject: ${message.subject}\n\n${message.text}\n`)
    return { delivered: false, mode: 'log' }
  }
  if (!transporter) {
    transporter = nodemailer.createTransport(smtpUrl)
  }
  await transporter.sendMail({
    from: String(config.mailFrom || 'Cadence <no-reply@cadence.local>'),
    to: message.to,
    subject: message.subject,
    text: message.text,
  })
  return { delivered: true, mode: 'smtp' }
}

export function appOrigin(event: H3Event): string {
  const config = useRuntimeConfig()
  const configured = String(config.public?.appUrl || '')
  if (configured) return configured.replace(/\/$/, '')
  return getRequestURL(event).origin.replace(/\/$/, '')
}
