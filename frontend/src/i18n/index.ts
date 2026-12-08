import i18n from 'i18next'
import { initReactI18next } from 'react-i18next'
import en from './en.json'
import th from './th.json'
import type { Lang } from './format'

const KEY = 'bpl.lang'

function initialLang(): Lang {
  try {
    const v = localStorage.getItem(KEY)
    if (v === 'th' || v === 'en') return v
  } catch { /* storage unavailable: fall back to default */ }
  return 'th'
}

export function setLanguage(lang: Lang) {
  try { localStorage.setItem(KEY, lang) } catch { /* ignore */ }
  void i18n.changeLanguage(lang)
}

void i18n.use(initReactI18next).init({
  resources: { en: { translation: en }, th: { translation: th } },
  lng: initialLang(),
  fallbackLng: 'en',
  interpolation: { escapeValue: false },
})

document.documentElement.lang = i18n.language
i18n.on('languageChanged', (l) => { document.documentElement.lang = l })

export const currentLang = (): Lang => (i18n.language === 'en' ? 'en' : 'th')
export default i18n
