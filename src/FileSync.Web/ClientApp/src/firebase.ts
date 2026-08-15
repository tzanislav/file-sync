import { getApp, getApps, initializeApp } from 'firebase/app'
import { getAuth } from 'firebase/auth'

const firebaseConfig = {
  apiKey: import.meta.env.VITE_FIREBASE_API_KEY,
  authDomain: import.meta.env.VITE_FIREBASE_AUTH_DOMAIN,
  projectId: import.meta.env.VITE_FIREBASE_PROJECT_ID,
  storageBucket: import.meta.env.VITE_FIREBASE_STORAGE_BUCKET,
  messagingSenderId: import.meta.env.VITE_FIREBASE_MESSAGING_SENDER_ID,
  appId: import.meta.env.VITE_FIREBASE_APP_ID,
}

const missingConfiguration = Object.entries(firebaseConfig)
  .filter(([, value]) => !value)
  .map(([name]) => name)

export const firebaseConfigurationError = missingConfiguration.length === 0
  ? null
  : `Missing Firebase browser configuration: ${missingConfiguration.join(', ')}.`

const firebaseApp = firebaseConfigurationError
  ? null
  : (getApps().length > 0 ? getApp() : initializeApp(firebaseConfig))

export const firebaseAuth = firebaseApp ? getAuth(firebaseApp) : null

export async function getFirebaseIdToken(): Promise<string> {
  const user = firebaseAuth?.currentUser

  if (!user) {
    throw new Error('Sign in with Firebase before using File Sync.')
  }

  return user.getIdToken()
}
