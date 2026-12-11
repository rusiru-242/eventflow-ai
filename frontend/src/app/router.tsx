import { createBrowserRouter, type RouteObject } from 'react-router-dom'
import { HomePage } from '@/features/system/home-page'

export const routes: RouteObject[] = [{ path: '/', element: <HomePage /> }]

export const router = createBrowserRouter(routes)
