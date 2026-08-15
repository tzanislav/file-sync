import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import './index.css'
import App from './App.tsx'
import FirebaseAuthenticationGate from './FirebaseAuthenticationGate.tsx'

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <FirebaseAuthenticationGate>
      <App />
    </FirebaseAuthenticationGate>
  </StrictMode>,
)
