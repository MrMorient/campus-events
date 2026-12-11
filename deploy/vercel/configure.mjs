import { writeFileSync } from 'node:fs';

const raw = process.env.CEMS_ORIGIN_URL;
if (!raw) {
  throw new Error('Set CEMS_ORIGIN_URL to your HTTPS ASP.NET Core origin.');
}

const origin = new URL(raw);
if (origin.protocol !== 'https:' || origin.pathname !== '/' || origin.search ||
    origin.hash || origin.username || origin.password) {
  throw new Error('CEMS_ORIGIN_URL must be a bare HTTPS origin such as https://cems-origin.onrender.com.');
}

const config = {
  $schema: 'https://openapi.vercel.sh/vercel.json',
  framework: null,
  outputDirectory: 'public',
  rewrites: [
    { source: '/', destination: origin.href },
    { source: '/:path*', destination: origin.href + ':path*' },
  ],
};
writeFileSync(new URL('vercel.json', import.meta.url), JSON.stringify(config, null, 2) + '\n');
