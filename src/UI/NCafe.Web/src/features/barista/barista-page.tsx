import { PageHeader } from '@/components/page-header'
import { Empty, EmptyHeader, EmptyMedia, EmptyTitle } from '@/components/ui/empty'
import { stations } from '@/lib/stations'

const { title, description, icon: StationIcon } = stations.barista

export function BaristaPage() {
  return (
    <>
      <PageHeader title={title} description={description} />
      <Empty className="min-h-64 border bg-card">
        <EmptyHeader>
          <EmptyMedia variant="icon"><StationIcon /></EmptyMedia>
          <EmptyTitle>Coming soon</EmptyTitle>
        </EmptyHeader>
      </Empty>
    </>
  )
}
