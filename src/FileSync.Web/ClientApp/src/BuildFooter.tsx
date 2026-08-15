import { buildInfo } from './buildInfo'

export default function BuildFooter() {
  return (
    <footer className="build-footer" aria-label="Client build information">
      <span>Build {buildInfo.id}</span>
      <span aria-hidden="true">·</span>
      <time dateTime={buildInfo.timestampUtc.replace(' UTC', 'Z').replace(' ', 'T')}>
        {buildInfo.timestampUtc}
      </time>
    </footer>
  )
}
