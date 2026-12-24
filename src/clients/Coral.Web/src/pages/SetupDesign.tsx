import { SetupMusic } from '../ui/AddFolder'
import { Column, Steps } from './Auth'

/** DESIGN ONLY: the first setup's second step. */
export function SetupDesign() {
  return (
    <Column wide>
      <Steps step={2} />
      <h2 className="auth-h2">Add your music</h2>
      <SetupMusic onDone={() => { location.hash = ''; location.pathname = '/settings/folders' }} />
    </Column>
  )
}
