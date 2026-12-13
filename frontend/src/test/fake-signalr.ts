/**
 * A stand-in for @microsoft/signalr in Vitest (registered in setup.ts): no network, and tests drive the server
 * side with `fakeHub.latest().emit('unreadCountChanged', { unread: 3 })`.
 */
type Handler = (...args: unknown[]) => void

export const HttpTransportType = { None: 0, WebSockets: 1, ServerSentEvents: 2, LongPolling: 4 } as const
export const HubConnectionState = {
  Disconnected: 'Disconnected',
  Connecting: 'Connecting',
  Connected: 'Connected',
  Disconnecting: 'Disconnecting',
  Reconnecting: 'Reconnecting',
} as const
export const LogLevel = { Trace: 0, Debug: 1, Information: 2, Warning: 3, Error: 4, Critical: 5, None: 6 } as const

export interface FakeOptions {
  accessTokenFactory?: () => string | Promise<string>
  transport?: number
}

export class FakeHubConnection {
  state: string = HubConnectionState.Disconnected
  readonly handlers = new Map<string, Handler[]>()
  readonly reconnected: Handler[] = []
  token: string | null = null
  startCalls = 0
  readonly url: string
  readonly options: FakeOptions

  constructor(url: string, options: FakeOptions) {
    this.url = url
    this.options = options
  }

  on(name: string, handler: Handler) {
    this.handlers.set(name, [...(this.handlers.get(name) ?? []), handler])
  }

  onreconnected(handler: Handler) {
    this.reconnected.push(handler)
  }

  async start() {
    this.startCalls += 1
    this.token = (await this.options.accessTokenFactory?.()) ?? null
    this.state = HubConnectionState.Connected
  }

  stop() {
    this.state = HubConnectionState.Disconnected
    return Promise.resolve()
  }

  /** The server sends `name` to this client. */
  emit(name: string, ...args: unknown[]) {
    for (const handler of this.handlers.get(name) ?? []) handler(...args)
  }
}

export const fakeHub = {
  connections: [] as FakeHubConnection[],
  latest(): FakeHubConnection {
    const last = this.connections.at(-1)
    if (!last) throw new Error('No hub connection was built.')
    return last
  },
  reset() {
    this.connections = []
  },
}

export class HubConnectionBuilder {
  private url = ''
  private options: FakeOptions = {}
  withUrl(url: string, options: FakeOptions = {}) {
    this.url = url
    this.options = options
    return this
  }
  withAutomaticReconnect() {
    return this
  }
  configureLogging() {
    return this
  }
  build() {
    const connection = new FakeHubConnection(this.url, this.options)
    fakeHub.connections.push(connection)
    return connection
  }
}
