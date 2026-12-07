import unittest
from html.parser import HTMLParser
from urllib.parse import parse_qs, urlsplit

from phone_ar import Session, ar_page


class PageLinks(HTMLParser):
    def __init__(self):
        super().__init__()
        self.in_details = 0
        self.links = []

    def handle_starttag(self, tag, attrs):
        if tag == 'details':
            self.in_details += 1
        elif tag == 'a':
            self.links.append((dict(attrs), self.in_details))

    def handle_endtag(self, tag):
        if tag == 'details':
            self.in_details -= 1


class PhoneLandingTests(unittest.TestCase):
    def test_safari_direct_preview_precedes_optional_native_editor(self):
        room = Session('의자 두 개', (2000, 1100, 800), b'', b'', 0, layout={'items': [{}, {}]})
        token = '1' * 32
        for origin in ('http://192.168.1.2:8080', 'http://[fd00::2]:8080'):
            with self.subTest(origin=origin):
                links = PageLinks()
                links.feed(ar_page(room, token, origin).decode())
                start, depth = links.links[0]
                self.assertEqual((start['rel'], start['href'], depth),
                                 ('ar', f'/ar/{token}/model.usdz#allowsContentScaling=0', 0))
                marker, depth = next((a, d) for a, d in links.links if '/floor.usdz' in a['href'])
                self.assertEqual(marker['rel'], 'ar')
                self.assertGreater(depth, 0)
                editor, depth = next((a, d) for a, d in links.links
                                     if a['href'].startswith('roomar-layout:'))
                self.assertGreater(depth, 0)
                self.assertEqual(parse_qs(urlsplit(editor['href']).query)['url'],
                                 [f'{origin}/ar/{token}'])


if __name__ == '__main__':
    unittest.main()
