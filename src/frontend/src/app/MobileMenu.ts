import { createContext, useContext } from 'react'

/** Opens the side navigation on narrow screens; provided by the app shell. */
export const MobileMenuContext = createContext<() => void>(() => {})
export const useOpenMobileMenu = () => useContext(MobileMenuContext)
