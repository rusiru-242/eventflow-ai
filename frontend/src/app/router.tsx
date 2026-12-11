import { createBrowserRouter, type RouteObject } from 'react-router-dom'
import { CheckEmailPage } from '@/features/auth/check-email-page'
import { ConfirmEmailPage } from '@/features/auth/confirm-email-page'
import { ForgotPasswordPage } from '@/features/auth/forgot-password-page'
import { LoginPage } from '@/features/auth/login-page'
import { MePage } from '@/features/auth/me-page'
import { ProtectedRoute } from '@/features/auth/protected-route'
import { RegisterPage } from '@/features/auth/register-page'
import { ResetPasswordPage } from '@/features/auth/reset-password-page'
import { HomePage } from '@/features/system/home-page'

export const routes: RouteObject[] = [
  { path: '/', element: <HomePage /> },
  { path: '/login', element: <LoginPage /> },
  { path: '/register', element: <RegisterPage /> },
  { path: '/register/check-email', element: <CheckEmailPage /> },
  { path: '/confirm-email', element: <ConfirmEmailPage /> },
  { path: '/forgot-password', element: <ForgotPasswordPage /> },
  { path: '/reset-password', element: <ResetPasswordPage /> },
  {
    element: <ProtectedRoute />,
    children: [{ path: '/me', element: <MePage /> }],
  },
]

export const router = createBrowserRouter(routes)
