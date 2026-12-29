import React, { type FC, useCallback, useEffect, useRef, useState } from 'react';

import { useApi } from 'hooks/useApi';
import './movieboxpro.scss';

interface MovieBoxProItem {
    id: number;
    boxType: number;
    title: string;
    year: number;
    rating: number;
    poster: string;
    inLibrary: boolean;
}

interface MovieBoxProSearchResponse {
    items?: MovieBoxProItem[];
    hasMore?: boolean;
    message?: string;
}

interface MovieBoxProAddResponse {
    added?: boolean;
    alreadyExists?: boolean;
    message?: string;
}

interface MovieBoxProResultsRowProps {
    query?: string;
}

const itemKey = (item: MovieBoxProItem) => `${item.boxType}-${item.id}`;

const getErrorStatus = (err: unknown): number | undefined => {
    if (typeof err !== 'object' || err === null) return undefined;
    const error = err as { status?: number; response?: { status?: number } };
    return error.status ?? error.response?.status;
};

const getErrorMessage = (err: unknown): string => {
    if (typeof err === 'object' && err !== null) {
        const error = err as { message?: string; body?: string };
        if (error.message) return error.message;
        if (error.body) return error.body;
    }
    return 'Unknown error.';
};

const isHiddenError = (err: unknown) => {
    const status = getErrorStatus(err);
    // The plugin endpoint needs admin rights and only exists when the plugin is installed.
    return status === 401 || status === 403 || status === 404;
};

/*
 * Shows MovieBoxPro catalogue results on the Jellyfin search page so titles
 * that are not in the library can be added without leaving the web client.
 */
const MovieBoxProResultsRow: FC<MovieBoxProResultsRowProps> = ({ query }) => {
    const { __legacyApiClient__, user } = useApi();
    const isAdmin = !!user?.Policy?.IsAdministrator;
    const trimmedQuery = query?.trim() || '';

    const [items, setItems] = useState<MovieBoxProItem[]>([]);
    const [page, setPage] = useState(1);
    const [hasMore, setHasMore] = useState(false);
    const [busy, setBusy] = useState(false);
    const [hidden, setHidden] = useState(false);
    const [addingKey, setAddingKey] = useState<string | null>(null);
    const [status, setStatus] = useState('');
    const [statusIsError, setStatusIsError] = useState(false);
    const requestId = useRef(0);

    const load = useCallback(async (searchQuery: string, nextPage: number, append: boolean) => {
        if (!__legacyApiClient__) return;

        const currentRequest = ++requestId.current;
        setBusy(true);
        setStatusIsError(false);
        if (append) {
            setStatus('Searching MovieBoxPro...');
        } else {
            setItems([]);
            setHasMore(false);
            setStatus('Searching MovieBoxPro...');
        }

        try {
            const url = __legacyApiClient__.getUrl('MovieBoxPro/Search', { query: searchQuery, page: nextPage });
            const result: MovieBoxProSearchResponse = await __legacyApiClient__.getJSON(url);
            if (currentRequest !== requestId.current) return;

            const newItems = result.items || [];
            setItems(prev => (append ? [...prev, ...newItems] : newItems));
            setPage(nextPage);
            setHasMore(!!result.hasMore);
            setStatus(!append && !newItems.length ? `No titles found on MovieBoxPro for "${searchQuery}".` : '');
        } catch (err) {
            if (currentRequest !== requestId.current) return;
            if (isHiddenError(err)) {
                setHidden(true);
                return;
            }
            setStatus(`MovieBoxPro search failed: ${getErrorMessage(err)}`);
            setStatusIsError(true);
        } finally {
            if (currentRequest === requestId.current) setBusy(false);
        }
    }, [__legacyApiClient__]);

    useEffect(() => {
        setAddingKey(null);
        if (!isAdmin || !__legacyApiClient__ || !trimmedQuery) {
            setItems([]);
            setHasMore(false);
            setStatus('');
            setStatusIsError(false);
            return;
        }

        setHidden(false);
        void load(trimmedQuery, 1, false);
        return () => { requestId.current++; };
    }, [isAdmin, __legacyApiClient__, trimmedQuery, load]);

    const addTitle = useCallback(async (item: MovieBoxProItem) => {
        if (!__legacyApiClient__) return;

        const key = itemKey(item);
        setAddingKey(key);
        setStatusIsError(false);
        setStatus(`Adding "${item.title}" to the library...`);

        try {
            const url = __legacyApiClient__.getUrl('MovieBoxPro/Search/Add', {
                id: item.id,
                boxType: item.boxType,
                title: item.title,
                year: item.year > 1800 ? item.year : 0
            });
            const result: MovieBoxProAddResponse = await __legacyApiClient__.ajax({ type: 'POST', url });
            setItems(prev => prev.map(i => (itemKey(i) === key ? { ...i, inLibrary: true } : i)));
            setStatus(result.message || (result.alreadyExists
                ? `"${item.title}" is already in the library.`
                : `Added "${item.title}" to the library.`));
        } catch (err) {
            setStatus(`Could not add "${item.title}": ${getErrorMessage(err)}`);
            setStatusIsError(true);
        } finally {
            setAddingKey(null);
        }
    }, [__legacyApiClient__]);

    if (!isAdmin || hidden || !trimmedQuery) return null;

    return (
        <div className='verticalSection movieBoxProResults'>
            <h2 className='sectionTitle sectionTitle-cards padded-left padded-right'>MovieBoxPro</h2>
            {status && (
                <div
                    className={`movieBoxProStatus padded-left padded-right${statusIsError ? ' error' : ''}`}
                    role='status'
                >
                    {status}
                </div>
            )}
            <div className='movieBoxProScroller'>
                {items.map(item => {
                    const key = itemKey(item);
                    const meta = [
                        item.year > 1800 ? String(item.year) : '',
                        item.boxType === 2 ? 'TV show' : 'Movie',
                        item.rating > 0 ? `IMDb ${item.rating}` : ''
                    ].filter(Boolean).join(' \u00b7 ');

                    return (
                        <div className='movieBoxProCard' key={key}>
                            <div className='movieBoxProPoster'>
                                <span className='material-icons movieBoxProPosterIcon' aria-hidden='true'>movie</span>
                                {/^https?:\/\//.test(item.poster) && (
                                    <img
                                        src={item.poster}
                                        alt=''
                                        loading='lazy'
                                        onError={e => { e.currentTarget.style.display = 'none'; }}
                                    />
                                )}
                            </div>
                            <div className='movieBoxProName' title={item.title}>{item.title || 'Untitled'}</div>
                            <div className='movieBoxProMeta'>{meta}</div>
                            {item.inLibrary ? (
                                <button type='button' className='movieBoxProAdd' disabled>In library</button>
                            ) : (
                                <button
                                    type='button'
                                    className='movieBoxProAdd'
                                    disabled={addingKey === key}
                                    onClick={() => void addTitle(item)}
                                >
                                    {addingKey === key ? 'Adding...' : 'Add'}
                                </button>
                            )}
                        </div>
                    );
                })}
                {hasMore && (
                    <div className='movieBoxProCard movieBoxProMoreCard'>
                        <button
                            type='button'
                            className='movieBoxProAdd movieBoxProMore'
                            disabled={busy}
                            onClick={() => void load(trimmedQuery, page + 1, true)}
                        >
                            {busy ? 'Loading...' : 'Show more'}
                        </button>
                    </div>
                )}
            </div>
        </div>
    );
};

export default MovieBoxProResultsRow;
