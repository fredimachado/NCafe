import { useEffect, useRef, useState } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import { ArrowUpDown, Package, Pencil, Plus, Trash2 } from 'lucide-react'
import { useMatch, useNavigate } from 'react-router'
import { toast } from 'sonner'
import { PageHeader } from '@/components/page-header'
import {
  AlertDialog, AlertDialogAction, AlertDialogCancel, AlertDialogContent, AlertDialogDescription,
  AlertDialogFooter, AlertDialogHeader, AlertDialogTitle,
} from '@/components/ui/alert-dialog'
import { Button } from '@/components/ui/button'
import { Card, CardAction, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'
import { Dialog, DialogTrigger } from '@/components/ui/dialog'
import { Empty, EmptyContent, EmptyHeader, EmptyMedia, EmptyTitle } from '@/components/ui/empty'
import { Skeleton } from '@/components/ui/skeleton'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { Tooltip, TooltipContent, TooltipTrigger } from '@/components/ui/tooltip'
import { isVersionConflict } from '@/lib/api'
import { formatCurrency } from '@/lib/format'
import { ProductDialog } from './product-dialog'
import {
  productsKey, useChangeProduct, useCreateProduct, useDeleteProduct, useProducts, waitForProducts,
  type Product, type ProductDetails,
} from './products'

const adminPath = '/admin'
const createPath = '/admin/create-product'
const columns = [
  { key: 'name', label: 'Name', className: 'pl-3 sm:pl-6' },
  { key: 'description', label: 'Description', className: 'hidden md:table-cell' },
  { key: 'price', label: 'Price', className: 'text-right' },
] satisfies { key: 'name' | 'description' | 'price'; label: string; className: string }[]

export function AdminPage() {
  const navigate = useNavigate()
  const creating = Boolean(useMatch(createPath))
  const products = useProducts()
  const createProduct = useCreateProduct()
  const changeProduct = useChangeProduct()
  const deleteProduct = useDeleteProduct()
  const queryClient = useQueryClient()
  const lifetime = useRef<AbortSignal>(null)
  const newProductButton = useRef<HTMLButtonElement>(null)
  const deleteButton = useRef<HTMLButtonElement>(null)
  const editButton = useRef<HTMLButtonElement>(null)
  const [selected, setSelected] = useState<Product | null>(null)
  const [editing, setEditing] = useState<Product | null>(null)
  const [sort, setSort] = useState<{ key: 'name' | 'price'; descending: boolean }>({ key: 'name', descending: false })

  useEffect(() => {
    const controller = new AbortController()
    lifetime.current = controller.signal
    return () => controller.abort()
  }, [])

  const sortedProducts = products.data?.toSorted((left, right) => {
    const order = sort.key === 'name' ? left.name.localeCompare(right.name) : left.price - right.price
    return sort.descending ? -order : order
  }) ?? []

  function closeCreateDialog() {
    void navigate(adminPath, { replace: true })
  }

  async function submitProduct(product: ProductDetails) {
    const signal = lifetime.current
    if (!signal || signal.aborted) return
    const knownIds = new Set(queryClient.getQueryData<Product[]>(productsKey)?.map(({ id }) => id))
    try {
      await createProduct.mutateAsync(product)
    } catch (error) {
      if (!signal.aborted) toast.error(error instanceof Error ? error.message : 'Could not create product.')
      return
    }
    if (signal.aborted) return
    toast.success(`${product.name} created`)
    closeCreateDialog()
    void waitForProducts({
      refetch: products.refetch,
      until: (list) => list.some(({ id, name }) => name === product.name && !knownIds.has(id)),
      signal,
    })
  }

  async function submitChange(details: ProductDetails) {
    const signal = lifetime.current
    const product = editing
    if (!signal || signal.aborted || !product) return
    let version: number
    try {
      version = await changeProduct.mutateAsync({ product, details })
    } catch (error) {
      if (signal.aborted) return
      // The hook has said so and reloaded the menu.
      if (isVersionConflict(error)) setEditing(null)
      else toast.error(error instanceof Error ? error.message : 'Could not save product.')
      return
    }
    if (signal.aborted) return
    toast.success(`${details.name} saved`)
    setEditing(null)
    void waitForProducts({
      refetch: products.refetch,
      until: (list) => list.some(({ id, version: projected }) => id === product.id && projected >= version),
      signal,
    })
  }

  return (
    <>
      <Dialog open={creating} onOpenChange={(open) => {
        if (open) void navigate(createPath)
        else if (!createProduct.isPending) closeCreateDialog()
      }}>
        <PageHeader title="Products" description="Manage the menu customers order from at the cashier."
          actions={<DialogTrigger asChild><Button ref={newProductButton}><Plus /> New product</Button></DialogTrigger>} />
        {creating && <ProductDialog onSubmit={submitProduct} pending={createProduct.isPending} />}
      </Dialog>
      <Dialog open={editing !== null} onOpenChange={(open) => { if (!open && !changeProduct.isPending) setEditing(null) }}>
        {editing && (
          <ProductDialog key={editing.id} product={editing} onSubmit={submitChange} pending={changeProduct.isPending}
            onCloseAutoFocus={(event) => {
              event.preventDefault()
              const button = editButton.current
              if (button?.isConnected) button.focus()
              else newProductButton.current?.focus()
            }} />
        )}
      </Dialog>

      {products.isError && !products.data ? (
        <Card role="alert" className="shadow-sm">
          <CardHeader>
            <CardTitle>Couldn’t load products</CardTitle>
            <CardDescription>{products.error.message}</CardDescription>
            <CardAction><Button variant="outline" disabled={products.isFetching} onClick={() => void products.refetch()}>Retry</Button></CardAction>
          </CardHeader>
        </Card>
      ) : !products.isPending && sortedProducts.length === 0 ? (
        <Card className="shadow-sm">
          <Empty className="min-h-64">
            <EmptyHeader>
              <EmptyMedia variant="icon"><Package /></EmptyMedia>
              <EmptyTitle>No products yet</EmptyTitle>
            </EmptyHeader>
            <EmptyContent><Button onClick={() => void navigate(createPath)}>Create your first product</Button></EmptyContent>
          </Empty>
        </Card>
      ) : (
        <Card className="gap-0 overflow-hidden py-0 shadow-sm">
          <div className="flex items-center gap-3 px-4 py-4 sm:px-6">
            <span className="grid size-9 shrink-0 place-items-center rounded-lg bg-accent text-accent-foreground">
              <Package aria-hidden className="size-4" />
            </span>
            <h2 className="text-sm font-medium">Menu items</h2>
            {products.isPending ? <Skeleton className="ml-auto h-4 w-16" /> : (
              <p className="ml-auto text-sm text-muted-foreground">{sortedProducts.length} {sortedProducts.length === 1 ? 'product' : 'products'}</p>
            )}
          </div>
          <Table aria-label="Products" aria-busy={products.isPending}>
            <TableHeader className="border-t bg-muted/60">
              <TableRow>
                {columns.map(({ key, label, className }) => (
                  <TableHead key={key} scope="col" className={className}
                    aria-sort={sort.key === key ? (sort.descending ? 'descending' : 'ascending') : undefined}>
                    {key === 'description' ? <span className="px-2.5">{label}</span> : (
                      <Button variant="ghost" size="sm" onClick={() => setSort((current) => ({
                        key, descending: current.key === key && !current.descending,
                      }))}>
                        {label} <ArrowUpDown aria-hidden className="text-muted-foreground" />
                      </Button>
                    )}
                  </TableHead>
                ))}
                <TableHead scope="col" className="w-20 sm:w-24"><span className="sr-only">Actions</span></TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {products.isPending ? [1, 2, 3].map((row) => (
                <TableRow key={row} aria-hidden>
                  <TableCell className="h-14 pl-5 sm:pl-8"><Skeleton className="h-4 w-28" /></TableCell>
                  <TableCell className="hidden md:table-cell"><Skeleton className="h-4 w-40" /></TableCell>
                  <TableCell><Skeleton className="ml-auto h-4 w-12" /></TableCell>
                  <TableCell><Skeleton className="mx-auto size-6" /></TableCell>
                </TableRow>
              )) : sortedProducts.map((product) => (
                <TableRow key={product.id}>
                  <TableCell className="h-14 max-w-0 wrap-anywhere whitespace-normal pl-5 font-medium sm:pl-8">{product.name}</TableCell>
                  <TableCell className="hidden max-w-0 wrap-anywhere whitespace-normal pl-5 text-muted-foreground md:table-cell">
                    {product.description}
                  </TableCell>
                  <TableCell className="pr-4 text-right font-mono tabular-nums">{formatCurrency(product.price)}</TableCell>
                  <TableCell className="text-center">
                    <Tooltip>
                      <TooltipTrigger asChild>
                        <Button variant="ghost" size="icon-sm" aria-label={`Edit ${product.name}`}
                          className="text-muted-foreground" onClick={(event) => {
                            editButton.current = event.currentTarget
                            setEditing(product)
                          }}>
                          <Pencil aria-hidden />
                        </Button>
                      </TooltipTrigger>
                      <TooltipContent>Edit</TooltipContent>
                    </Tooltip>
                    <Tooltip>
                      <TooltipTrigger asChild>
                        <Button variant="ghost" size="icon-sm" aria-label={`Delete ${product.name}`} disabled={deleteProduct.isPending}
                          className="text-muted-foreground hover:text-destructive" onClick={(event) => {
                            deleteButton.current = event.currentTarget
                            setSelected(product)
                          }}>
                          <Trash2 aria-hidden />
                        </Button>
                      </TooltipTrigger>
                      <TooltipContent>Delete</TooltipContent>
                    </Tooltip>
                  </TableCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
        </Card>
      )}

      <AlertDialog open={selected !== null} onOpenChange={(open) => { if (!open) setSelected(null) }}>
        <AlertDialogContent onCloseAutoFocus={(event) => {
          event.preventDefault()
          const button = deleteButton.current
          if (button?.isConnected && !button.disabled) button.focus()
          else newProductButton.current?.focus()
        }}>
          <AlertDialogHeader>
            <AlertDialogTitle>Delete {selected?.name}?</AlertDialogTitle>
            <AlertDialogDescription>This removes the product from the cashier’s menu.</AlertDialogDescription>
          </AlertDialogHeader>
          <AlertDialogFooter>
            <AlertDialogCancel>Cancel</AlertDialogCancel>
            <AlertDialogAction variant="destructive" onClick={() => { if (selected) deleteProduct.mutate(selected) }}>Delete</AlertDialogAction>
          </AlertDialogFooter>
        </AlertDialogContent>
      </AlertDialog>
    </>
  )
}
