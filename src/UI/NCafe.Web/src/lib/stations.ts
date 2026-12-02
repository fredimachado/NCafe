import { Coffee, Settings, ShoppingBag } from 'lucide-react'

export const stations = {
  admin: {
    path: '/admin',
    title: 'Admin',
    description: 'Manage the menu and set product prices.',
    icon: Settings,
  },
  cashier: {
    path: '/cashier',
    title: 'Cashier',
    description: 'Take orders at the counter.',
    icon: ShoppingBag,
  },
  barista: {
    path: '/barista',
    title: 'Barista',
    description: 'See what’s in the queue and mark orders ready.',
    icon: Coffee,
  },
}
