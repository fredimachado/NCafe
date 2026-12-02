import {
  useMutation, useQuery, useQueryClient, type UseMutationResult, type UseQueryResult,
} from '@tanstack/react-query'
import { toast } from 'sonner'
import { z } from 'zod'
import { apiFetch, isVersionConflict } from '@/lib/api'
import { useConfig } from '@/lib/config-context'

const productsSchema = z.array(z.object({
  id: z.string(), name: z.string(), price: z.number(), version: z.number().int().nonnegative(),
}))
export type Product = z.infer<typeof productsSchema>[number]
type CreateProduct = Pick<Product, 'name' | 'price'>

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

export function useCreateProduct(): UseMutationResult<void, Error, CreateProduct> {
  const { adminBaseAddress } = useConfig()
  return useMutation({ mutationFn: (body) => apiFetch<void>(adminBaseAddress, '/products', { method: 'POST', body }) })
}

export function useDeleteProduct(): UseMutationResult<void, Error, Product> {
  const { adminBaseAddress } = useConfig()
  const queryClient = useQueryClient()
  return useMutation<void, Error, Product, unknown>({
    mutationFn: ({ id, version }) =>
      apiFetch<void>(adminBaseAddress, `/products/${encodeURIComponent(id)}?version=${version}`, { method: 'DELETE' }),
    onMutate: async ({ id }) => {
      await queryClient.cancelQueries({ queryKey: productsKey })
      const previous = queryClient.getQueryData<Product[]>(productsKey)
      queryClient.setQueryData<ReadonlySet<string>>(deletedIdsKey, (ids) => new Set(ids).add(id))
      queryClient.setQueryData<Product[]>(productsKey, (products) => products?.filter((product) => product.id !== id))
      return () => {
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
    },
    onError: (error, { name }, restore) => {
      if (typeof restore === 'function') restore()
      if (isVersionConflict(error)) {
        void queryClient.invalidateQueries({ queryKey: productsKey })
        toast.error(`${name} was changed elsewhere`, { description: 'The menu has been reloaded.' })
        return
      }
      toast.error(error.message)
    },
    onSuccess: (_, { name }) => toast.success(`${name} deleted`),
  })
}

export async function waitForProduct({ refetch, name, knownIds, signal }: {
  refetch: UseQueryResult<Product[]>['refetch']
  name: string
  knownIds: ReadonlySet<string>
  signal: AbortSignal
}) {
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
    if (result.data?.some((product) => product.name === name && !knownIds.has(product.id))) break
  }
}
