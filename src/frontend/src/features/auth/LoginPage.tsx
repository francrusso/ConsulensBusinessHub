const messages: Record<string, string> = {
  domain: 'Puoi accedere solo con un account Google Workspace aziendale.',
  unverified: "L'indirizzo email dell'account Google non è verificato.",
  'not-enabled': 'Il tuo account non è abilitato al Business Hub. Chiedi a un amministratore di abilitarlo.',
  disabled: 'Il tuo account è disattivato. Rivolgiti a un amministratore.',
  'account-mismatch': 'Questo indirizzo è collegato a un altro account Google. Rivolgiti a un amministratore.',
  failed: 'Accesso non riuscito. Riprova.',
}

export function LoginPage() {
  const error = new URLSearchParams(window.location.search).get('error')
  const returnUrl = window.location.pathname === '/login' ? '/' : window.location.pathname + window.location.search
  const message = error ? (messages[error] ?? messages.failed) : null

  return (
    <main className="flex min-h-screen items-center justify-center bg-canvas p-6">
      <section aria-labelledby="login-title" className="w-full max-w-[400px] rounded-2xl border bg-card px-8 pt-9 pb-8">
        <img src="/business-hub-logo.png" alt="" className="mb-7 h-10 w-auto" />
        <h1 id="login-title" className="text-[20px] leading-7 font-medium text-title">Accedi al Business Hub</h1>
        <p className="mt-1 mb-6 text-[14px] leading-5 text-muted-foreground">Usa il tuo account Google Workspace aziendale.</p>
        {message && (
          <div role="alert" className="mb-5 rounded-[10px] border border-[#f5c6cc] bg-[#fff8f8] px-3 py-2.5 text-[14px] text-danger-foreground">
            {message}
          </div>
        )}
        <a
          href={`/api/v1/auth/login?returnUrl=${encodeURIComponent(returnUrl)}`}
          className="inline-flex h-[38px] w-full items-center justify-center rounded-[7px] bg-primary px-4 text-sm font-medium text-primary-foreground no-underline hover:bg-[#2058d8] focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
        >
          Accedi con Google
        </a>
      </section>
    </main>
  )
}
