import { setupServer } from 'msw/node'

export const API = 'http://localhost:5000'

/** Shared MSW server. Each test registers the handlers it needs with `server.use(...)`. */
export const server = setupServer()
