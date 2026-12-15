document.addEventListener('alpine:init', () => {
    Alpine.data('digitalExpedientApp', (initialId) => ({
        selectedMemberId: initialId,
        selectMember(id) {
            this.selectedMemberId = id;
        },
        statusFilter: new URLSearchParams(window.location.search).get('StatusFilter') || 'all',
        // "all", or a branch only for this page: ?branch= does not change the current branch (ADR 0009).
        showBranch(value) {
            const query = new URLSearchParams({ StatusFilter: this.statusFilter });
            query.set(value === 'all' ? 'AllBranches' : 'branch', value === 'all' ? 'true' : value);
            window.location.search = query.toString();
        },
        setFilter(filter) {
            this.statusFilter = filter;
            this.$nextTick(() => {
                document.body.dispatchEvent(new Event('reloadMembersList'));
            });
        }
    }))
});