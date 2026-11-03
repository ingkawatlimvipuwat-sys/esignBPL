import type { TFunction } from 'i18next'
import { ApiError } from '../api/client'

/** Translates an API failure with the first matching `${prefix}.${type}` key, then the status, then a generic message. */
export function errorMessage(t: TFunction, e: unknown, prefix: string, fallbackKey = 'common.error'): string {
  if (e instanceof ApiError) {
    for (const k of [`${prefix}.${e.type}`, `${prefix}.status${e.status}`]) {
      const s = t(k, { defaultValue: '' })
      if (s) return s
    }
  }
  return t(fallbackKey)
}

export const isStatus = (e: unknown, status: number, type?: string) => e instanceof ApiError && e.status === status && (!type || e.type === type)
