# Using the phone app away from home

RevoScope's phone app is made for your home network. Your PC only accepts phones on that network, and that isn't changing for now. If you want to reach your own PC from somewhere else, these are ways to do it.

This is a workaround for personal use, not a supported RevoScope feature. It follows from how RevoScope and Tailscale work, but we haven't tested it from start to finish yet. Tell us how it goes on [Discord](https://discord.gg/P2dc452cVe).

| What you have | Use | Cost | What you get |
|---|---|---|---|
| A second device that stays on at home | [Tailscale](#tailscale-with-a-second-device) | Free | The phone app itself |
| No second device, and you're happy to buy one | The same, with a Raspberry Pi or similar | The price of the device | The phone app itself |
| No second device | [Remote desktop](#remote-desktop-no-second-device) | Free | Your PC's screen, not the phone app |

## Tailscale with a second device

[Tailscale](https://tailscale.com/) is a private network between your own devices. Its Personal plan is free and is for non-commercial use only.

**Why a second device?** Putting Tailscale on just the PC and the phone does **not** work: RevoScope turns away Tailscale's addresses. A second device at home passes the connection on, so to your PC it looks like it comes from your own network.

**You need** a device that stays on, on the same network as the PC (not the guest Wi-Fi): an old laptop or mini PC, a Raspberry Pi, or an Apple TV.

1. **Pair your phone at home** the normal way, as in [Set it up](../README.md#phone-app).
2. **Give your PC a fixed address.** In your router, reserve the PC's IP address (often called *DHCP reservation*). The steps below use `192.168.1.50` as an example. Use your PC's own address.
3. **Make the second device a subnet router.** Install Tailscale on it and follow [Tailscale's subnet router steps](https://tailscale.com/docs/features/subnet-routers) for that kind of device, including IP forwarding. Share only your PC's address, with `/32` on the end:
   - Windows (PowerShell): `tailscale set --advertise-routes=192.168.1.50/32`
   - Linux or Raspberry Pi: `sudo tailscale set --advertise-routes=192.168.1.50/32`
   - Apple TV: add `192.168.1.50/32` as a subnet route in the Tailscale app.
4. **Approve the route.** In Tailscale's admin console, open **Machines**, pick the second device, and allow the route under **Subnets**.
5. **Keep it running.** In the admin console, turn off key expiry for the second device. On Windows, also turn on [Run unattended](https://tailscale.com/docs/how-to/run-unattended).
6. **Install Tailscale on your phone**, sign in to the same account and turn it on.
7. **Test it:** turn your phone's Wi-Fi off, then open RevoScope.

You don't need Tailscale on the gaming PC.

### What to expect

- **Alerts don't arrive on mobile data.** The app only watches for them while the phone is on Wi-Fi.
- **Your PC has to be on and awake.** If you shut it down or put it to sleep from away, you can't wake it from the app.
- **Only add your own devices** to your Tailscale account. The route lets them reach your PC. A phone still has to be paired to use RevoScope.

## Remote desktop (no second device)

[Chrome Remote Desktop](https://remotedesktop.google.com/access) is free. Set it up on the PC with a strong PIN, then sign in with the same Google account on your phone. You see your PC's screen, including RevoScope's own window, from anywhere. Protect that Google account with two-step verification, because it can control your PC.

## Please don't forward ports

Don't open RevoScope's port on your router to the internet. The PC refuses those connections, and an open port only adds risk.
