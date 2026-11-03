import { useTranslation } from 'react-i18next'
import { setLanguage } from '../i18n'

export function LanguageToggle() {
  const { t, i18n } = useTranslation()
  return (
    <div role="group" aria-label={t('lang.label')} className="lang-toggle">
      <button type="button" lang="th" aria-pressed={i18n.language === 'th'} onClick={() => setLanguage('th')}>{t('lang.th')}</button>
      <button type="button" lang="en" aria-pressed={i18n.language === 'en'} onClick={() => setLanguage('en')}>{t('lang.en')}</button>
    </div>
  )
}
