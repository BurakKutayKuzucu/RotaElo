// Zero-dependency build helper for Vercel/Netlify deploys:
// Generates runtime config.js from environment variables without ever committing secrets.
import { writeFileSync } from 'node:fs';

const url = (process.env.SUPABASE_URL || '').trim();
const anonKey = (process.env.SUPABASE_ANON_KEY || '').trim();

const content = `window.ROTAELO_ENV = ${JSON.stringify({
  SUPABASE_URL: url,
  SUPABASE_ANON_KEY: anonKey
})};\n`;

writeFileSync('./config.js', content, 'utf8');
console.log(url && anonKey ? 'Generated config.js from env.' : 'Generated empty config.js (configure in PWA settings).');
