import type { ButtonHTMLAttributes } from 'react'

type ButtonVariant = 'primary' | 'secondary' | 'success' | 'danger'
type ButtonSize = 'sm' | 'md'

const VARIANTS: Record<ButtonVariant, string> = {
  primary: 'bg-accent text-accent-fg hover:bg-accent-hover',
  secondary: 'bg-surface2 border border-edge text-content hover:bg-edge',
  // White on these needs AA (4.5:1) at rest *and* under the pointer, so hover darkens rather than lightens:
  // green-600 is 3.2:1 and green-500 lower still, red-500 3.6:1. These sit outside the token palette that
  // themeContrast.test.ts gates, so it is the smoke suite's axe scan, hovered as well as at rest, that holds them.
  success: 'bg-green-700 text-white hover:bg-green-800',
  danger: 'bg-red-600 text-white hover:bg-red-700',
}

const SIZES: Record<ButtonSize, string> = {
  sm: 'px-2 py-0.5 text-xs',
  md: 'px-3 py-1.5 text-sm',
}

interface ButtonProps extends ButtonHTMLAttributes<HTMLButtonElement> {
  variant?: ButtonVariant
  size?: ButtonSize
}

/** Shared button. `variant` = primary | secondary | success | danger; `size` = sm | md. */
export default function Button({
  variant = 'primary',
  size = 'md',
  className = '',
  ...rest
}: ButtonProps) {
  return (
    <button
      className={`rounded transition-colors disabled:opacity-50 ${VARIANTS[variant]} ${SIZES[size]} ${className}`}
      {...rest}
    />
  )
}
