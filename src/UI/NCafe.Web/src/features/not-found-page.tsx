import { ArrowLeft, MapPinOff } from 'lucide-react'
import { Link } from 'react-router'
import { Button } from '@/components/ui/button'
import { Empty, EmptyContent, EmptyDescription, EmptyHeader, EmptyMedia, EmptyTitle } from '@/components/ui/empty'

export function NotFoundPage() {
  return (
    <Empty className="min-h-72 border bg-card sm:min-h-88">
      <EmptyHeader>
        <EmptyMedia variant="icon"><MapPinOff /></EmptyMedia>
        <EmptyTitle><h1 className="text-xl font-semibold">Page not found</h1></EmptyTitle>
        <EmptyDescription>The address may have changed.</EmptyDescription>
      </EmptyHeader>
      <EmptyContent>
        <Button asChild variant="outline">
          <Link to="/"><ArrowLeft /> Back to Home</Link>
        </Button>
      </EmptyContent>
    </Empty>
  )
}
