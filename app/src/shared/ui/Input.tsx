import type { ComponentPropsWithRef } from 'react'

const base = 'bg-surface2 border border-edge rounded px-2 py-1 text-content'

// `ComponentPropsWithRef` rather than the plain attribute types so a caller can hold a ref to the underlying
// element — needed to move focus to a control the user just revealed (see useFocusOnMount). React 19 passes
// `ref` as an ordinary prop, so it rides along in `...rest` with no forwardRef wrapper.
export function Input({ className = '', ...rest }: ComponentPropsWithRef<'input'>) {
  return <input className={`${base} ${className}`} {...rest} />
}

export function Select({ className = '', children, ...rest }: ComponentPropsWithRef<'select'>) {
  return (
    <select className={`${base} ${className}`} {...rest}>
      {children}
    </select>
  )
}

export function Textarea({ className = '', ...rest }: ComponentPropsWithRef<'textarea'>) {
  return <textarea className={`${base} ${className}`} {...rest} />
}
