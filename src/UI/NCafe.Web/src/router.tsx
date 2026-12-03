import { createBrowserRouter, type RouteObject } from 'react-router'
import { AppLayout } from '@/components/app-layout'
import { AdminPage } from '@/features/admin/admin-page'
import { BaristaPage } from '@/features/barista/barista-page'
import { CashierPage } from '@/features/cashier/cashier-page'
import { HomePage } from '@/features/home/home-page'
import { NotFoundPage } from '@/features/not-found-page'
import { PickupPage } from '@/features/pickup/pickup-page'
import { stations } from '@/lib/stations'

export const routes: RouteObject[] = [
  {
    element: <AppLayout />,
    children: [
      { index: true, handle: 'Home', element: <HomePage /> },
      { path: stations.admin.path, handle: stations.admin.title, element: <AdminPage /> },
      { path: '/admin/create-product', handle: stations.admin.title, element: <AdminPage /> },
      { path: stations.cashier.path, handle: stations.cashier.title, element: <CashierPage /> },
      { path: stations.barista.path, handle: stations.barista.title, element: <BaristaPage /> },
      { path: stations.pickup.path, handle: stations.pickup.title, element: <PickupPage /> },
      { path: '*', handle: 'Page not found', element: <NotFoundPage /> },
    ],
  },
]

export function createAppRouter() {
  return createBrowserRouter(routes)
}
