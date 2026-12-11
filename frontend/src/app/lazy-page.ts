import { lazy, type ComponentType, type LazyExoticComponent } from 'react'

type Module<P> = { default: ComponentType<P> }

export type LazyPage<P> = LazyExoticComponent<ComponentType<P>> & {
  /** Starts loading the chunk; resolves when it is ready. Safe to call many times. */
  preload: () => Promise<Module<P>>
}

/**
 * React.lazy with preloading. Once the chunk has been loaded (by `preload()` or a first render), later renders
 * get the component synchronously instead of suspending, so prefetched pages appear without a loading flash.
 */
export function lazyPage<P extends object>(load: () => Promise<Module<P>>): LazyPage<P> {
  let loaded: Module<P> | undefined
  let pending: Promise<Module<P>> | undefined

  const preload = () => {
    pending ??= load().then((module) => {
      loaded = module
      return module
    })
    return pending
  }

  const Component = lazy<ComponentType<P>>(() => {
    if (loaded) {
      const module = loaded
      // A synchronous thenable: React reads the module in the same render instead of suspending.
      const thenable = {
        then: (resolve: (value: Module<P>) => void) => {
          resolve(module)
        },
      }
      return thenable as unknown as Promise<Module<P>>
    }
    return preload()
  })

  return Object.assign(Component, { preload })
}
