import * as React from 'react'

import { rewindHooks } from './hookDispatcher.js'

export function renderText(element: React.ReactElement): string {
  const walk = (node: unknown): string => {
    if (node == null || typeof node === 'boolean') return ''
    if (typeof node === 'string' || typeof node === 'number') return String(node)
    if (Array.isArray(node)) return node.map(walk).join(' ')
    if (React.isValidElement(node)) {
      const el = node as React.ReactElement<{ children?: unknown }>
      const type = el.type as unknown
      if (typeof type === 'function') {
        rewindHooks()
        const result = (type as (p: unknown) => unknown)(el.props)
        return walk(result)
      }
      return walk((el.props as { children?: unknown }).children)
    }
    return ''
  }
  return walk(element)
}

export function findAllElements(
  node: unknown,
  predicate: (el: React.ReactElement<Record<string, unknown>>) => boolean,
): Array<React.ReactElement<Record<string, unknown>>> {
  const results: Array<React.ReactElement<Record<string, unknown>>> = []
  const walk = (curr: unknown) => {
    if (!curr || typeof curr !== 'object') return
    if (Array.isArray(curr)) {
      curr.forEach(walk)
      return
    }
    if (React.isValidElement(curr)) {
      const el = curr as React.ReactElement<Record<string, unknown>>
      if (predicate(el)) results.push(el)

      const type = el.type as unknown
      if (typeof type === 'function') {
        try {
          rewindHooks()
          const rendered = (type as (p: unknown) => unknown)(el.props)
          walk(rendered)
        } catch {
          // ignore hook/state issues in plain walk
        }
      }
      if (el.props && 'children' in el.props) {
        walk(el.props.children)
      }
    }
  }
  walk(node)
  return results
}
