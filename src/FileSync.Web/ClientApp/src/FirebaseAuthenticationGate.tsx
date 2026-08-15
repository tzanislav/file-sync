import { useEffect, useState } from 'react'
import { GoogleAuthProvider, onAuthStateChanged, signInWithPopup, signOut, type User } from 'firebase/auth'
import BuildFooter from './BuildFooter'
import { firebaseAuth, firebaseConfigurationError } from './firebase'

interface FirebaseAuthenticationGateProps {
  children: React.ReactNode
}

export default function FirebaseAuthenticationGate({ children }: FirebaseAuthenticationGateProps) {
  const [user, setUser] = useState<User | null>(firebaseAuth?.currentUser ?? null)
  const [isLoading, setIsLoading] = useState(Boolean(firebaseAuth))
  const [error, setError] = useState<string | null>(null)

  useEffect(() => {
    if (!firebaseAuth) {
      return undefined
    }

    return onAuthStateChanged(firebaseAuth, (authenticatedUser) => {
      setUser(authenticatedUser)
      setIsLoading(false)
    })
  }, [])

  const handleSignIn = async () => {
    if (!firebaseAuth) {
      return
    }

    setError(null)

    try {
      await signInWithPopup(firebaseAuth, new GoogleAuthProvider())
    } catch (signInError) {
      setError(signInError instanceof Error ? signInError.message : 'Firebase sign-in failed.')
    }
  }

  if (firebaseConfigurationError) {
    return <AuthenticationMessage title="Firebase configuration is required" message={firebaseConfigurationError} />
  }

  if (isLoading) {
    return <AuthenticationMessage title="Checking sign-in" message="Loading Firebase authentication…" />
  }

  if (!user) {
    return (
      <main className="authentication-page">
        <section className="authentication-card" aria-labelledby="firebase-sign-in-title">
          <p className="eyebrow">File Sync diagnostics</p>
          <h1 id="firebase-sign-in-title">Sign in to continue</h1>
          <p>Use the same Firebase account as Adimari to access the NAS catalog and diagnostics.</p>
          {error && <p className="authentication-error" role="alert">{error}</p>}
          <button type="button" onClick={() => void handleSignIn()}>Sign in with Google</button>
        </section>
        <BuildFooter />
      </main>
    )
  }

  return (
    <>
      <div className="authenticated-user-bar">
        <span>{user.email ?? 'Firebase user'}</span>
        <button type="button" onClick={() => void signOut(firebaseAuth!)}>Sign out</button>
      </div>
      {children}
    </>
  )
}

function AuthenticationMessage({ title, message }: { title: string; message: string }) {
  return (
    <main className="authentication-page">
      <section className="authentication-card">
        <p className="eyebrow">File Sync diagnostics</p>
        <h1>{title}</h1>
        <p>{message}</p>
      </section>
      <BuildFooter />
    </main>
  )
}
