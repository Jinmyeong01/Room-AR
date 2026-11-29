import base64
from copy import deepcopy
import json
import struct
import unittest

from types import SimpleNamespace
from phone_ar import Handoffs, handle_ar
from phone_layout import checked_handoff_layout


def fixture():
    pts = []
    tris = []
    items = []
    for i, x in enumerate((-1.,1.)):
        first = len(tris)
        start = len(pts)
        pts.extend((x+u,y,z) for u,y,z in ((-.5,0,-.5),(.5,0,-.5),(0,1,.5),(0,0,.5)))
        tris.extend((a+start,b+start,c+start) for a,b,c in ((0,1,2),(3,2,1),(3,0,2),(0,3,1)))
        items.append({'name':'같은 의자','firstTriangle':first,'triangleCount':4,
                      'x':x,'z':0.,'yaw':0.,'width':1.,'depth':1.})
    raw = (struct.pack('<4sII',b'RMV1',len(pts),len(tris)) +
           b''.join(struct.pack('<fff',*p) for p in pts) + b''.join(struct.pack('<III',*t) for t in tris))
    layout = {'items':items,'floor':{'outline':[{'x':x,'z':z} for x,z in ((-3,-3),(3,-3),(3,3),(-3,3))]}}
    return layout,raw


class PhoneLayoutTests(unittest.TestCase):
    def test_duplicate_instances_and_clean_details(self):
        layout, raw = fixture()
        data = {'name':'가구 배치','widthMm':3000,'heightMm':1000,'depthMm':1000,
                'meshBase64':base64.b64encode(raw).decode(),'layout':layout}
        layout['floor']['planImageBase64'] = 'not sent to phone'
        layout['items'][1]['projectId'] = 'not sent to phone'
        sessions = Handoffs()
        token = sessions.create(data)
        stored = sessions.get(token)
        expected,_ = fixture()
        self.assertEqual(stored.layout,expected)
        sent = []
        handler = SimpleNamespace(command='GET', server=SimpleNamespace(handoffs=sessions), _json=sent.append)
        self.assertTrue(handle_ar(handler, '/ar/'+token+'/details.json'))
        self.assertEqual(json.loads(json.dumps(sent[0]))['layout'],expected)
        self.assertNotIn('not sent',json.dumps(stored.layout))
        self.assertGreater(sessions.used,len(stored.mesh)+len(stored.package))
        self.assertIsNone(checked_handoff_layout(None,raw))
        self.assertIsNone(sessions.get(sessions.create({k:v for k,v in data.items() if k!='layout'})).layout)

    def test_invalid_face_slices_and_geometry(self):
        layout,raw = fixture()
        def invalid(field,value):
            changed=deepcopy(layout)
            changed['items'][1][field]=value
            with self.assertRaises(ValueError):
                checked_handoff_layout(changed, raw)
        for issue in (('firstTriangle',3),('firstTriangle',5),('triangleCount',3),
                      ('triangleCount',True),('name',''),('yaw',float('nan')),('depth',0)):
            invalid(*issue)
        broken=bytearray(raw)
        struct.pack_into('<I',broken,12+8*12+4*12,0)
        with self.assertRaisesRegex(ValueError,'정점'):
            checked_handoff_layout(layout,broken)
        layout['floor']['outline'][1],layout['floor']['outline'][2]=layout['floor']['outline'][2],layout['floor']['outline'][1]
        with self.assertRaises(ValueError):
            checked_handoff_layout(layout,raw)

    def test_concave_outline_and_analyzed_floor_keep_holes(self):
        layout,raw=fixture()
        outline=[(-3,-3),(3,-3),(3,3),(.1,3),(.1,0),(-.1,0),(-.1,3),(-3,3)]
        layout['floor']={'outline':[{'x':x,'z':z} for x,z in outline], 'rects':[]}
        self.assertEqual(checked_handoff_layout(layout,raw)['floor'],{'outline':layout['floor']['outline']})
        # Four disjoint strips leave a 20 cm hole in the middle.
        strips=[(-3,-3,6,3.9),(-3,.9,2.9,.2),(.1,.9,2.9,.2),(-3,1.1,6,1.9)]
        layout['floor']={'outline':None, 'rects':[{'x':x,'z':z,'width':w,'depth':d} for x,z,w,d in strips]}
        self.assertEqual(checked_handoff_layout(layout,raw)['floor'],{'rects':layout['floor']['rects']})
        layout['floor']['rects'].append(layout['floor']['rects'][0])
        with self.assertRaisesRegex(ValueError,'겹칩니다'):
            checked_handoff_layout(layout,raw)

    def test_unsupported_floor_and_item_counts(self):
        layout,raw=fixture()
        for floor in (None, {'outline':[]}, {'outline':{}, 'rects':[]}, {'rects':[{'x':0,'z':0,'depth':1,'width':-1}]},
                      {'rects':[{'x':0,'z':0,'depth':1,'width':1}]*16385}, {'outline':[{'x':0,'z':0}]*257}):
            layout['floor'] = floor
            with self.assertRaises(ValueError):
                checked_handoff_layout(layout,raw)
        layout,_=fixture()
        layout['items']=[layout['items'][0]]*513
        with self.assertRaises(ValueError):
            checked_handoff_layout(layout,raw)


if __name__ == '__main__':
    unittest.main()
