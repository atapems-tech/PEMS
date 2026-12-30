// PEMS — Authenticated Load & Concurrency Baseline
//
// The load test of PEMS (k6), the only one in this repository.
//
// Two scenarios at the same time:
//   general_users   - 200 accounts (loadtestNNN, EngineeringManager) that open six kinds of pages in random order (dashboard, document register, global
//                     search, document detail, transmittal, equipment), as a real user does.
//   audit_log_admin - 10 accounts (loadtestadminNN, SystemAdmin): only an administrator may read the audit log, so this group stays small and fixed.
//
// Each virtual user signs in once, not in each iteration: the cookie jar k6 keeps for each virtual user holds the session.
//
// VUS sets how many users, DURATION how long. Each step (smoke, 20, 50, 100, 150, 200) is a run of its own, to compare with the figures of the database; go up
// step by step.

import http from 'k6/http';
import { check, sleep } from 'k6';
import { Counter, Trend, Rate } from 'k6/metrics';

const BASE = __ENV.BASE_URL || 'http://localhost:5089';
// SCRUM-17: no password in source; use the one given to tools/LoadTestSeed (k6 run -e PEMS_LOADTEST_PASSWORD=...).
const PASSWORD = __ENV.PEMS_LOADTEST_PASSWORD;
if (!PASSWORD) {
    throw new Error('Set PEMS_LOADTEST_PASSWORD (k6 run -e PEMS_LOADTEST_PASSWORD=...).');
}
const GENERAL_USER_COUNT = 200;
const ADMIN_USER_COUNT = 10;

const VUS = parseInt(__ENV.VUS || '2', 10);
const DURATION = __ENV.DURATION || '90s';
const RAMP = __ENV.RAMP || '20s';
const ADMIN_VUS = Math.min(parseInt(__ENV.ADMIN_VUS || '3', 10), ADMIN_USER_COUNT);

// documents with few and many revisions
const DOC_LOW = 21221;    // 1 revision
const DOC_MEDIUM = 25700; // 10 revisions
const DOC_HIGH = 24382;   // 26 revisions, the one that needs AsSplitQuery

const EQUIPMENT_ID = 14619;
const TRANSMITTAL_ID = 6260;

export const errorRate = new Rate('pems_error_rate');
const loginTrend = new Trend('pems_login_duration', true);
const dashboardTrend = new Trend('pems_dashboard_duration', true);
const registerTrend = new Trend('pems_document_register_duration', true);
const searchTrend = new Trend('pems_global_search_duration', true);
const detailTrend = new Trend('pems_document_detail_duration', true);
const workflowTrend = new Trend('pems_document_workflow_duration', true);
const transmittalTrend = new Trend('pems_transmittal_duration', true);
const equipmentTrend = new Trend('pems_equipment_duration', true);
const auditLogTrend = new Trend('pems_audit_log_duration', true);
const loginFailures = new Counter('pems_login_failures');

export const options = {
    // SCRUM-535: keep the login cookie across iterations; k6 clears the cookie jar on every iteration by default, which makes the
    // one-login-per-VU session fail with 401 from the second iteration on.
    noCookiesReset: true,
    scenarios: {
        general_users: {
            executor: 'ramping-vus',
            exec: 'generalSession',
            startVUs: 0,
            stages: [
                { duration: RAMP, target: VUS },
                { duration: DURATION, target: VUS },
                { duration: '10s', target: 0 },
            ],
            gracefulRampDown: '10s',
        },
        audit_log_admin: {
            executor: 'ramping-vus',
            exec: 'auditLogSession',
            startVUs: 0,
            stages: [
                { duration: RAMP, target: ADMIN_VUS },
                { duration: DURATION, target: ADMIN_VUS },
                { duration: '10s', target: 0 },
            ],
            gracefulRampDown: '10s',
        },
    },
    thresholds: {
        // The usual limits for business pages. A miss does not fail a build; k6 marks it in its summary.
        http_req_failed: ['rate<0.01'],
        pems_error_rate: ['rate<0.01'],
        http_req_duration: ['p(95)<3000'],
    },
};

function extractAntiforgeryToken(html) {
    const match = html.match(/name="__RequestVerificationToken"[^>]*value="([^"]*)"/);
    return match ? match[1] : '';
}

function login(username) {
    const loginPageRes = http.get(`${BASE}/Account/Login`, { tags: { name: 'GET /Account/Login' } });
    const token = extractAntiforgeryToken(loginPageRes.body);

    const start = Date.now();
    const res = http.post(
        `${BASE}/Account/Login`,
        {
            __RequestVerificationToken: token,
            UserName: username,
            Password: PASSWORD,
            RememberMe: 'false',
        },
        { tags: { name: 'POST /Account/Login' }, redirects: 0 }
    );
    loginTrend.add(Date.now() - start);

    const ok = check(res, { 'login succeeded (302)': (r) => r.status === 302 });
    if (!ok) loginFailures.add(1);
    errorRate.add(!ok);
    return ok;
}

// one sign-in for each virtual user, not for each iteration
let sessionUser = null;

function ensureLoggedIn(userPrefix, userCount) {
    if (sessionUser) return true;
    const vuSlot = ((__VU - 1) % userCount) + 1;
    const padded = String(vuSlot).padStart(userPrefix === 'loadtestadmin' ? 2 : 3, '0');
    const username = `${userPrefix}${padded}`;
    const ok = login(username);
    if (ok) sessionUser = username;
    return ok;
}

function timedGet(url, trend, name) {
    const start = Date.now();
    const res = http.get(url, { tags: { name } });
    trend.add(Date.now() - start);
    const ok = check(res, { [`${name} => 200`]: (r) => r.status === 200 });
    errorRate.add(!ok);
    return res;
}

export function generalSession() {
    if (!ensureLoggedIn('loadtest', GENERAL_USER_COUNT)) {
        sleep(1);
        return;
    }

    // the dashboard
    timedGet(`${BASE}/`, dashboardTrend, 'Scenario02_Dashboard');
    sleep(randomThinkTime());

    // the document register: first page, paging, filters of project, discipline and status, search by number and title
    const registerVariant = randomInt(0, 4);
    let registerUrl = `${BASE}/DocumentRegister?page=1`;
    if (registerVariant === 1) registerUrl = `${BASE}/DocumentRegister?page=2`;
    else if (registerVariant === 2) registerUrl = `${BASE}/DocumentRegister?status=Issued&page=1`;
    else if (registerVariant === 3) registerUrl = `${BASE}/DocumentRegister?q=PI-DWG&page=1`;
    timedGet(registerUrl, registerTrend, 'Scenario03_DocumentRegister');
    sleep(randomThinkTime());

    // the global search: a common word, a rare word, a document number, a part of a title
    const searchTerms = ['PI', 'DWG', 'J-80-PI-DWG-1300-0045', 'Datasheet', 'valve'];
    const term = searchTerms[randomInt(0, searchTerms.length - 1)];
    timedGet(`${BASE}/GlobalSearch?q=${encodeURIComponent(term)}`, searchTrend, 'Scenario04_GlobalSearch');
    sleep(randomThinkTime());

    // a document with few, some and many revisions
    const docVariant = randomInt(0, 2);
    const docId = docVariant === 0 ? DOC_LOW : docVariant === 1 ? DOC_MEDIUM : DOC_HIGH;
    timedGet(`${BASE}/EngineeringDocuments/Details/${docId}`, detailTrend, 'Scenario05_DocumentDetail');
    sleep(randomThinkTime());

    // the workflow of a document: only read (the tabs history and workflow); submit and approve are left out, so no false history is made
    timedGet(`${BASE}/EngineeringDocuments/Details/${DOC_HIGH}#workflow`, workflowTrend, 'Scenario06_WorkflowReadOnly');
    sleep(randomThinkTime());

    // transmittals: list and details, only read
    if (randomInt(0, 1) === 0) {
        timedGet(`${BASE}/Transmittal`, transmittalTrend, 'Scenario07_TransmittalList');
    } else {
        timedGet(`${BASE}/Transmittal/Details/${TRANSMITTAL_ID}`, transmittalTrend, 'Scenario07_TransmittalDetail');
    }
    sleep(randomThinkTime());

    // equipment: list, search and details
    if (randomInt(0, 1) === 0) {
        timedGet(`${BASE}/Equipment?q=PI`, equipmentTrend, 'Scenario08_EquipmentList');
    } else {
        timedGet(`${BASE}/Equipment/Details/${EQUIPMENT_ID}`, equipmentTrend, 'Scenario08_EquipmentDetail');
    }
    sleep(randomThinkTime());
}

export function auditLogSession() {
    if (!ensureLoggedIn('loadtestadmin', ADMIN_USER_COUNT)) {
        sleep(1);
        return;
    }

    // the audit log: no filter, by entity, by user, sorted by time
    const variant = randomInt(0, 3);
    let url = `${BASE}/Admin/AuditLog?page=1`;
    if (variant === 1) url = `${BASE}/Admin/AuditLog?entityName=EngineeringDocument&page=1`;
    else if (variant === 2) url = `${BASE}/Admin/AuditLog?userName=admin&page=1`;
    else if (variant === 3) url = `${BASE}/Admin/AuditLog?page=2`;

    timedGet(url, auditLogTrend, 'Scenario09_AuditLog');
    sleep(randomThinkTime());
}

function randomInt(min, max) {
    return Math.floor(Math.random() * (max - min + 1)) + min;
}

function randomThinkTime() {
    // the pause of a real user between two clicks; without it only the raw capacity of the server is measured
    return 1 + Math.random() * 2;
}
