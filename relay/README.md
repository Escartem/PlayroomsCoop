# Relay

A small Cloudflare Worker that passes messages between the players of a room, so that nobody has to open a port. It runs
on Cloudflare's free plan and stores nothing.

## Setting it up

**1. Get an account and Node.js.** Sign up at [dash.cloudflare.com](https://dash.cloudflare.com/sign-up), which needs no
credit card, and confirm your email address. Install a current LTS version of [Node.js](https://nodejs.org).

**2. Open a terminal in this folder** (`relay`). All commands below run here.

**3. Make your config.** Copy the example, then print a random key:

```
copy wrangler.example.jsonc wrangler.jsonc
node -p "crypto.randomUUID()"
```

Open `wrangler.jsonc` and put the key in place of `REPLACE-ME`:

```
"vars": { "KEY": "your key" },
```

The key is part of the relay's address and works like a password. Git ignores `wrangler.jsonc`, so it won't be published.

**4. Log in.** This opens your browser, where you allow access:

```
npx wrangler login
```

If npx asks whether to install `wrangler`, say yes.

**5. Deploy it:**

```
npx wrangler deploy
```

If your account has no `workers.dev` address yet, wrangler asks you to choose one. At the end it prints the address of your
relay, like `https://playrooms-relay.<your name>.workers.dev`. A new address can take a few minutes to work.

**6. Check it.** Open that address with `/` and your key after it in the browser:

```
https://playrooms-relay.<your name>.workers.dev/<your key>
```

It should say `The relay is running`. Without the right key it says `Not found`.

**7. Tell the mod.** Save the same address, with the key, as the only line of a file named `relay.txt`. Put it in the
repository's main folder and build the mod, or put it directly into `BepInEx\plugins\PlayroomsCoop`. Restart the game,
press F8, then F9: you should see a code.

## Giving it to friends

Give them your whole `BepInEx\plugins\PlayroomsCoop` folder. It contains `relay.txt`, so they don't have to set up anything.

Don't publish `relay.txt`. Everyone who has it can open rooms on your account.

## Changing it later

- **Updating:** run `npx wrangler deploy` again after a change in `src/index.js` or `wrangler.jsonc`. A new version of the
  mod alone doesn't need it.
- **A new key**, if the old one got out: change it in `wrangler.jsonc`, deploy, and change `relay.txt` for everyone.
- **Removing it:** `npx wrangler delete`

## What the free plan allows

The limit that matters is [100,000 Durable Object requests a day](https://developers.cloudflare.com/durable-objects/platform/pricing/).
Every 20 messages that players send count as one request, and each player sends up to 20 per second. That's enough for
almost 14 hours a day with two players, or 7 with four. The count starts again at midnight UTC. Beyond the limit, the
relay stops working until then, but nothing is charged.

## Running it locally

For the tests. It uses the key from your `wrangler.jsonc`:

```
npx wrangler dev --port 8791
```

Its address is then `http://127.0.0.1:8791/<your key>`. Stop it with Ctrl+C.

## Troubleshooting

| Problem | |
|---|---|
| `Not found` in the browser, or "The relay refused the address" in the game | The key is missing or wrong. The address has to end with `/` and the `KEY` from `wrangler.jsonc`. If you changed it there, deploy again |
| The browser can't find the address | Wait a few minutes after the first deploy, and check it for typos |
| "Can't reach the relay" in the game | Open the address in the browser. If it works there, a firewall or VPN may block the game |
| "No room with that code" | The host has to be in the room, and both need the same `relay.txt` |
| It worked, and suddenly doesn't any more | The day's free limit may be used up, see [above](#what-the-free-plan-allows) |
| `wrangler` complains about Node.js | Install the current LTS version |
