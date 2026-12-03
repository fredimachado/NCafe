import {
  useMutation, useQuery, useQueryClient, type UseMutationResult, type UseQueryResult,
} from '@tanstack/react-query'
import { toast } from 'sonner'
import { z } from 'zod'
import { apiFetch, isVersionConflict } from '@/lib/api'
import { useConfig } from '@/lib/config-context'

const productsSchema = z.array(z.object({
  id: z.string(), name: z.string(), description: z.string(), price: z.number(), version: z.number().int().nonnegative(),
}))
export type Product = z.infer<typeof productsSchema>[number]
export type ProductDetails = Pick<Product, 'name' | 'description' | 'price'>
const changedSchema = z.object({ version: z.number().int().nonnegative() })

export const productsKey = ['admin', 'products']
const deletedIdsKey = ['admin', 'deleted-product-ids']

export function useProducts(): UseQueryResult<Product[]> {
  const { adminBaseAddress } = useConfig()
  return useQuery({
    queryKey: productsKey,
    queryFn: async ({ client, signal }) => {
      const products = productsSchema.parse(await apiFetch<unknown>(adminBaseAddress, '/products', { signal }))
      const deletedIds = client.getQueryData<ReadonlySet<string>>(deletedIdsKey)
      if (!deletedIds?.size) return products

      // A projection refresh can still include a product whose deletion was sent.
      const visibleProducts = products.filter(({ id }) => !deletedIds.has(id))
      const stillProjected = new Set(products.filter(({ id }) => deletedIds.has(id)).map(({ id }) => id))
      client.setQueryData(deletedIdsKey, stillProjected)
      return visibleProducts
    },
    retry: false,
    refetchOnWindowFocus: false,
  })
}

export function useCreateProduct(): UseMutationResult<void, Error, ProductDetails> {
  const { adminBaseAddress } = useConfig()
  return useMutation({ mutationFn: (body) => apiFetch<void>(adminBaseAddress, '/products', { method: 'POST', body }) })
}

/** Resolves the product's new version. A version conflict reloads the menu and says so, like a delete's. */
export function useChangeProduct(): UseMutationResult<number, Error, { product: Product; details: ProductDetails }> {
  const { adminBaseAddress } = useConfig()
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: async ({ product, details }) => changedSchema.parse(await apiFetch<unknown>(
      adminBaseAddress, `/products/${encodeURIComponent(product.id)}`,
      { method: 'PUT', body: { ...details, version: product.version } },
    )).version,
    onError: (error, { product }) => {
      if (!isVersionConflict(error)) return
      void queryClient.invalidateQueries({ queryKey: productsKey })
      toast.error(`${product.name} was changed elsewhere`, { description: 'Reloading the menu.' })
    },
  })
}

export function useDeleteProduct(): UseMutationResult<void, Error, Product> {
  const { adminBaseAddress } = useConfig()
  const queryClient = useQueryClient()
  return useMutation<void, Error, Product, { reloadCancelled: boolean, restore: () => void }>({
    mutationFn: ({ id, version }) =>
      apiFetch<void>(adminBaseAddress, `/products/${encodeURIComponent(id)}?version=${version}`, { method: 'DELETE' }),
    onMutate: async ({ id }) => {
      await queryClient.cancelQueries({ queryKey: productsKey })
      // A cancelled conflict reload leaves the menu invalidated; the writes below clear that flag, so read it first.
      const reloadCancelled = queryClient.getQueryState(productsKey)?.isInvalidated === true
      const previous = queryClient.getQueryData<Product[]>(productsKey)
      queryClient.setQueryData<ReadonlySet<string>>(deletedIdsKey, (ids) => new Set(ids).add(id))
      queryClient.setQueryData<Product[]>(productsKey, (products) => products?.filter((product) => product.id !== id))
      const restore = () => {
        queryClient.setQueryData<ReadonlySet<string>>(deletedIdsKey, (ids) => {
          const remaining = new Set(ids)
          remaining.delete(id)
          return remaining
        })
        const removed = previous?.find((product) => product.id === id)
        queryClient.setQueryData<Product[]>(productsKey, (products) => {
          if (!products) return previous
          if (!removed || products.some((product) => product.id === id)) return products
          return [...products, removed]
        })
      }
      return { reloadCancelled, restore }
    },
    onError: (error, { name }, context) => {
      context?.restore()
      if (isVersionConflict(error)) {
        void queryClient.invalidateQueries({ queryKey: productsKey })
        toast.error(`${name} was changed elsewhere`, { description: 'Reloading the menu.' })
        return
      }
      toast.error(error.message)
    },
    onSuccess: (_, { name }) => toast.success(`${name} deleted`),
    // Replaces a reload this delete cancelled. A reload this delete's own conflict started is joined, not restarted.
    onSettled: (_data, _error, _product, context) => {
      if (context?.reloadCancelled) void queryClient.invalidateQueries({ queryKey: productsKey }, { cancelRefetch: false })
    },
  })
}

/** Refetches the menu until it satisfies `until` (Admin's projection catches up after a write), at most 5 times. */
export async function waitForProducts({ refetch, until, signal }: {
  refetch: UseQueryResult<Product[]>['refetch']
  until: (products: Product[]) => boolean
  signal: AbortSignal
}): Promise<void> {
  for (let attempt = 0; attempt < 5 && !signal.aborted; attempt += 1) {
    if (attempt > 0) {
      await new Promise<void>((resolve) => {
        const stop = () => {
          clearTimeout(timer)
          signal.removeEventListener('abort', stop)
          resolve()
        }
        const timer = setTimeout(stop, 600)
        signal.addEventListener('abort', stop, { once: true })
      })
    }
    if (signal.aborted) break

    const result = await refetch({ cancelRefetch: false })
    if (result.data && until(result.data)) break
  }
}
