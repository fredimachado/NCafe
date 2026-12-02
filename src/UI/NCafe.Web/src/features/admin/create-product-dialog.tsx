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

const productForm = z.object({
  name: z.string().trim().min(1, 'Enter a product name.').max(100, 'Use 100 characters or fewer.'),
  price: z.coerce.number<string>().positive('Enter a price greater than zero.').multipleOf(0.01, 'Use at most two decimal places.'),
})

export function CreateProductDialog({ onCreate, pending }: {
  onCreate: (product: z.output<typeof productForm>) => Promise<void>
  pending: boolean
}) {
  const { register, handleSubmit, formState: { errors, isSubmitting } } = useForm({
    resolver: zodResolver(productForm),
    defaultValues: { name: '', price: '' },
  })
  const busy = pending || isSubmitting

  return (
    <DialogContent className="sm:max-w-md">
      <DialogHeader>
        <DialogTitle className="text-lg">Create product</DialogTitle>
        <DialogDescription>Set the name and price for the new menu item.</DialogDescription>
      </DialogHeader>
      <form onSubmit={handleSubmit(onCreate)} noValidate className="grid gap-5">
        <FieldGroup>
          <Field data-invalid={Boolean(errors.name)}>
            <FieldLabel htmlFor="product-name">Name</FieldLabel>
            <Input id="product-name" placeholder="e.g. Flat white" autoComplete="off" disabled={pending}
              aria-invalid={Boolean(errors.name)} aria-describedby={errors.name ? 'product-name-error' : undefined}
              {...register('name')} />
            <FieldError id="product-name-error" errors={[errors.name]} />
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
          <Button type="submit" disabled={busy}>
            {busy && <LoaderCircle aria-hidden className="motion-safe:animate-spin" />}
            Create product
          </Button>
        </DialogFooter>
      </form>
    </DialogContent>
  )
}
