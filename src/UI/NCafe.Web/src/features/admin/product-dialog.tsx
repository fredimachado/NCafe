import { zodResolver } from '@hookform/resolvers/zod'
import { LoaderCircle } from 'lucide-react'
import { useForm } from 'react-hook-form'
import { z } from 'zod'
import { Button } from '@/components/ui/button'
import {
  DialogClose, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle,
} from '@/components/ui/dialog'
import { Field, FieldError, FieldGroup, FieldLabel } from '@/components/ui/field'
import { Input } from '@/components/ui/input'
import type { Product } from './products'

const productForm = z.object({
  // Product.MaxNameLength in NCafe.Admin.Domain.
  name: z.string().trim().min(1, 'Enter a product name.').max(100, 'Use 100 characters or fewer.'),
  // Product.MaxDescriptionLength in NCafe.Admin.Domain.
  description: z.string().trim().max(200, 'Use 200 characters or fewer.'),
  price: z.coerce.number<string>().positive('Enter a price greater than zero.').multipleOf(0.01, 'Use at most two decimal places.'),
})

/**
 * Edits `product` when given (pre-filled, Save disabled until a field changes); otherwise creates one.
 * Radix returns focus only to a DialogTrigger; a dialog opened otherwise passes onCloseAutoFocus.
 */
export function ProductDialog({ product, onSubmit, pending, onCloseAutoFocus }: {
  product?: Product
  onSubmit: (details: z.output<typeof productForm>) => Promise<void>
  pending: boolean
  onCloseAutoFocus?: (event: Event) => void
}) {
  const { register, handleSubmit, formState: { errors, isSubmitting, isDirty } } = useForm({
    resolver: zodResolver(productForm),
    defaultValues: product
      ? { name: product.name, description: product.description, price: String(product.price) }
      : { name: '', description: '', price: '' },
  })
  const busy = pending || isSubmitting
  const action = product ? 'Save changes' : 'Create product'

  return (
    <DialogContent className="sm:max-w-md" onCloseAutoFocus={onCloseAutoFocus}>
      <DialogHeader>
        <DialogTitle className="text-lg">{product ? 'Edit product' : 'Create product'}</DialogTitle>
        <DialogDescription>
          {product ? 'Change what the cashier’s menu shows for this item.' : 'Set the name, description and price for the new menu item.'}
        </DialogDescription>
      </DialogHeader>
      <form onSubmit={handleSubmit(onSubmit)} noValidate className="grid gap-5">
        <FieldGroup>
          <Field data-invalid={Boolean(errors.name)}>
            <FieldLabel htmlFor="product-name">Name</FieldLabel>
            <Input id="product-name" placeholder="e.g. Flat white" autoComplete="off" disabled={pending}
              aria-invalid={Boolean(errors.name)} aria-describedby={errors.name ? 'product-name-error' : undefined}
              {...register('name')} />
            <FieldError id="product-name-error" errors={[errors.name]} />
          </Field>
          <Field data-invalid={Boolean(errors.description)}>
            <FieldLabel htmlFor="product-description">Description</FieldLabel>
            <Input id="product-description" placeholder="Optional, e.g. Espresso and steamed milk" autoComplete="off"
              disabled={pending} aria-invalid={Boolean(errors.description)}
              aria-describedby={errors.description ? 'product-description-error' : undefined}
              {...register('description')} />
            <FieldError id="product-description-error" errors={[errors.description]} />
          </Field>
          <Field data-invalid={Boolean(errors.price)}>
            <FieldLabel htmlFor="product-price">Price</FieldLabel>
            <div className="relative">
              <span aria-hidden className="pointer-events-none absolute inset-y-0 left-3 flex items-center font-mono text-muted-foreground">$</span>
              <Input id="product-price" type="number" inputMode="decimal" min="0.01" step="0.01" placeholder="0.00"
                className="pl-7 font-mono tabular-nums" disabled={pending}
                aria-invalid={Boolean(errors.price)} aria-describedby={errors.price ? 'product-price-error' : undefined}
                {...register('price')} />
            </div>
            <FieldError id="product-price-error" errors={[errors.price]} />
          </Field>
        </FieldGroup>
        <DialogFooter>
          <DialogClose asChild><Button type="button" variant="outline" disabled={busy}>Cancel</Button></DialogClose>
          <Button type="submit" disabled={busy || (product !== undefined && !isDirty)}>
            {busy && <LoaderCircle aria-hidden className="motion-safe:animate-spin" />}
            {action}
          </Button>
        </DialogFooter>
      </form>
    </DialogContent>
  )
}
