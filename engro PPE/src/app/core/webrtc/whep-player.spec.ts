import { WhepPlayer } from './whep-player';

// VAPT F-1: MediaMTX only serves the live feed to logged-in users, so the WHEP
// offer must carry the user's access token as a Bearer header.
describe('WhepPlayer auth', () => {
  it('sends the access token as a Bearer header on the WHEP offer', async () => {
    const fetchSpy = spyOn(window, 'fetch').and.resolveTo(new Response('denied', { status: 401 }));
    const player = new WhepPlayer({
      url: 'http://127.0.0.1:8889/cam-live-01/whep',
      video: document.createElement('video'),
      autoReconnect: false,
      getAccessToken: () => 'abc.def.ghi',
    });
    await player.start();
    player.stop();
    expect(fetchSpy).toHaveBeenCalled();
    const init = fetchSpy.calls.first().args[1] as RequestInit;
    expect((init.headers as Record<string, string>)['Authorization']).toBe('Bearer abc.def.ghi');
  });

  it('sends no Authorization header when there is no token', async () => {
    const fetchSpy = spyOn(window, 'fetch').and.resolveTo(new Response('denied', { status: 401 }));
    const player = new WhepPlayer({
      url: 'http://127.0.0.1:8889/cam-live-01/whep',
      video: document.createElement('video'),
      autoReconnect: false,
      getAccessToken: () => null,
    });
    await player.start();
    player.stop();
    const init = fetchSpy.calls.first().args[1] as RequestInit;
    expect('Authorization' in (init.headers as Record<string, string>)).toBeFalse();
  });
});
